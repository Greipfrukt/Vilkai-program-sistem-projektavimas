from __future__ import annotations

from datetime import date, datetime
from typing import Any

from ..domain import errors
from ..domain.entities import Membership, NewNotification, Page, Task, UserRef
from ..domain.enums import NotificationType, TaskChange, TaskStatus
from ..domain.groups import team_group
from ..domain.ports import Clock, EventPublisher, TaskRepository, TeamRepository, UnitOfWork, UserRepository
from ..domain.rules.cursor import decode_cursor, encode_cursor
from ..domain.rules.tasks import STATUS_LABELS, TRANSITIONS, can_assign_to, can_manage_task
from .notifications import NotificationService
from .permissions import PermissionService
from .system_messages import SystemMessageService

CALENDAR_MAX_DAYS = 62
EDITABLE_FIELDS = ("title", "description", "due_date")


class TaskService:
    def __init__(self, tasks: TaskRepository, teams: TeamRepository, users: UserRepository,
                 permissions: PermissionService, system: SystemMessageService, notifications: NotificationService,
                 events: EventPublisher, uow: UnitOfWork, clock: Clock) -> None:
        self._tasks = tasks
        self._teams = teams
        self._users = users
        self._permissions = permissions
        self._system = system
        self._notifications = notifications
        self._events = events
        self._uow = uow
        self._clock = clock

    def list(self, user_id: int, team_id: int, status: TaskStatus | None, assignee_id: int | None,
             cursor: str | None, limit: int) -> Page[Task]:
        self._permissions.membership(team_id, user_id)
        after = decode_cursor(cursor, kinds=(datetime, int)) if cursor else None
        rows = self._tasks.page(team_id, status, assignee_id, after, limit + 1)
        items = rows[:limit]
        next_cursor = encode_cursor(items[-1].updated_at, items[-1].id) if len(rows) > limit else None
        return Page(items, next_cursor)

    def get(self, user_id: int, task_id: int) -> Task:
        task = self._tasks.get(task_id)
        if task is None or self._teams.membership(task.team_id, user_id) is None:
            raise errors.TaskNotFound()
        return task

    def create(self, user_id: int, team_id: int, title: str, description: str, due_date: date | None,
               assignee_id: int | None) -> Task:
        now = self._clock.now()
        with self._uow.atomic():
            membership = self._permissions.manager(team_id, user_id)
            actor = self._users.get(user_id).ref
            task = Task(id=None, team_id=team_id, title=title, description=description, status=TaskStatus.OPEN,
                        created_by=actor, created_at=now, updated_at=now, due_date=due_date)
            assignee = self._assignable(membership, task, assignee_id) if assignee_id is not None else None
            task.assignee = assignee
            task = self._tasks.add(task)
            self._events.event(team_group(team_id), "task.created",
                               {"task": task, "changeType": TaskChange.CREATED, "changedBy": user_id})
            self._system.post(team_id, f"@{actor.tag} created the task “{title}”")
            if assignee:
                self._system.post(team_id, f"@{actor.tag} assigned the task “{title}” to “@{assignee.tag}”")
                self._notify(task, NotificationType.TASK_ASSIGNED, user_id, [assignee.id])
            return task

    def edit(self, user_id: int, task_id: int, changes: dict[str, Any]) -> Task:
        with self._uow.atomic():
            task, membership = self._locked(user_id, task_id)
            if not can_manage_task(membership.role, user_id, task):
                raise errors.Forbidden()
            if task.status is TaskStatus.DONE:
                raise errors.TaskAlreadyDone()
            for name in EDITABLE_FIELDS:
                if name in changes:
                    setattr(task, name, changes[name])
            task.updated_at = self._clock.now()
            self._tasks.save(task)
            self._events.event(team_group(task.team_id), "task.updated",
                               {"task": task, "changeType": TaskChange.EDITED, "changedBy": user_id})
            return task

    def delete(self, user_id: int, task_id: int) -> None:
        with self._uow.atomic():
            task, membership = self._locked(user_id, task_id)
            if not can_manage_task(membership.role, user_id, task):
                raise errors.Forbidden()
            self._tasks.delete(task_id)
            self._events.event(team_group(task.team_id), "task.deleted", {"teamId": task.team_id, "taskId": task_id})

    def assign(self, user_id: int, task_id: int, assignee_id: int | None) -> Task:
        with self._uow.atomic():
            task, membership = self._locked(user_id, task_id)
            actor = self._users.get(user_id).ref
            if assignee_id is None:
                # Spec 5.2 "Abandon": the assignee cannot unassign themselves, they ask an Owner or Admin.
                if not can_manage_task(membership.role, user_id, task) or _is_assignee(task, user_id):
                    raise errors.Forbidden()
                self._ensure_not_done(task)
                if task.assignee is None:
                    return task
                previous, previous_status = task.assignee, task.status
                task.assignee, task.status = None, TaskStatus.OPEN
                task = self._assigned(task, previous, user_id, f"@{actor.tag} unassigned the task “{task.title}”")
                if previous_status is not TaskStatus.OPEN:
                    self._notify(task, NotificationType.TASK_STATUS_CHANGED, user_id, [task.created_by.id, previous.id])
                return task
            assignee = self._assignable(membership, task, assignee_id)
            self._ensure_not_done(task)
            if task.assignee and task.assignee.id == assignee.id:
                return task
            previous, task.assignee = task.assignee, assignee
            text = f"@{actor.tag} assigned the task “{task.title}” to “@{assignee.tag}”"
            task = self._assigned(task, previous, user_id, text)
            self._notify(task, NotificationType.TASK_ASSIGNED, user_id, [assignee.id])
            return task

    def take(self, user_id: int, task_id: int) -> Task:
        with self._uow.atomic():
            task, _ = self._locked(user_id, task_id)
            if task.assignee is not None:
                raise errors.TaskAlreadyAssigned()
            if task.status is not TaskStatus.OPEN:
                raise errors.InvalidStatusTransition(extra={"task": task})
            actor = self._users.get(user_id).ref
            task.assignee = actor
            return self._assigned(task, None, user_id, f"@{actor.tag} took the task “{task.title}”")

    def change_status(self, user_id: int, task_id: int, status: TaskStatus, comment: str | None) -> Task:
        with self._uow.atomic():
            task, membership = self._locked(user_id, task_id)
            previous_status, previous_assignee = task.status, task.assignee
            actor = self._users.get(user_id).ref
            if status is TaskStatus.OPEN:
                text = self._reopen(task, membership, user_id)
            else:
                text = self._advance(task, membership, user_id, actor, status, comment)
            task.updated_at = self._clock.now()
            self._tasks.save(task)
            self._events.event(team_group(task.team_id), "task.updated", {
                "task": task, "changeType": TaskChange.STATUS_CHANGED, "changedBy": user_id,
                "previousStatus": previous_status,
            })
            self._system.post(task.team_id, text)
            recipients = [task.created_by.id] + ([previous_assignee.id] if previous_assignee else [])
            self._notify(task, NotificationType.TASK_STATUS_CHANGED, user_id, recipients)
            return task

    def my_tasks(self, user_id: int, start: date, end: date) -> list[Task]:
        if end < start or (end - start).days > CALENDAR_MAX_DAYS:
            raise errors.ValidationFailed("to", f"The range must be 0-{CALENDAR_MAX_DAYS} days.")
        return self._tasks.due_for(user_id, self._teams.team_ids_for_user(user_id), start, end)

    def _reopen(self, task: Task, membership: Membership, user_id: int) -> str:
        if task.status in (TaskStatus.OPEN, TaskStatus.DONE):
            raise errors.InvalidStatusTransition(extra={"task": task})
        if not can_manage_task(membership.role, user_id, task) or _is_assignee(task, user_id):
            raise errors.Forbidden()
        task.assignee, task.status = None, TaskStatus.OPEN
        return f"@{self._users.get(user_id).tag} moved the task “{task.title}” to {STATUS_LABELS[TaskStatus.OPEN]}"

    def _advance(self, task: Task, membership: Membership, user_id: int, actor: UserRef, status: TaskStatus,
                 comment: str | None) -> str:
        transition = TRANSITIONS.get((task.status, status))
        if transition is None:
            raise errors.InvalidStatusTransition(extra={"task": task})
        is_assignee = task.assignee is not None and task.assignee.id == user_id
        if not (membership.role.is_manager or (transition.assignee_allowed and is_assignee)):
            raise errors.Forbidden()
        if transition.needs_assignee and task.assignee is None:
            raise errors.InvalidStatusTransition(extra={"task": task})
        if transition.needs_comment and not comment:
            raise errors.ValidationFailed("comment", "A comment is required when returning a task to In progress.")
        task.status = status
        if status is TaskStatus.DONE:
            task.completed_at, task.review_comment = self._clock.now(), None
            return f"@{actor.tag} approved the task “{task.title}”"
        if transition.needs_comment:
            task.review_comment = comment
            return f"@{actor.tag} returned the task “{task.title}” to “{STATUS_LABELS[status]}”"
        return f"@{actor.tag} moved the task “{task.title}” to {STATUS_LABELS[status]}"

    def _assignable(self, membership: Membership, task: Task, assignee_id: int) -> UserRef:
        target = self._teams.membership(task.team_id, assignee_id)
        if target is None:
            raise errors.MemberNotFound()
        if not can_assign_to(membership.role, membership.user_id, task, target.role):
            raise errors.Forbidden()
        return self._users.get(assignee_id).ref

    def _assigned(self, task: Task, previous: UserRef | None, user_id: int, text: str) -> Task:
        task.updated_at = self._clock.now()
        self._tasks.save(task)
        self._events.event(team_group(task.team_id), "task.updated", {
            "task": task, "changeType": TaskChange.ASSIGNED, "changedBy": user_id, "previousAssignee": previous,
        })
        self._system.post(task.team_id, text)
        return task

    def _locked(self, user_id: int, task_id: int) -> tuple[Task, Membership]:
        task = self._tasks.get_for_update(task_id)
        membership = self._teams.membership(task.team_id, user_id) if task else None
        if task is None or membership is None:
            raise errors.TaskNotFound()
        return task, membership

    @staticmethod
    def _ensure_not_done(task: Task) -> None:
        if task.status is TaskStatus.DONE:
            raise errors.TaskAlreadyDone()

    def _notify(self, task: Task, kind: NotificationType, actor_id: int, recipients: list[int]) -> None:
        now = self._clock.now()
        targets = dict.fromkeys(r for r in recipients if r != actor_id and self._teams.membership(task.team_id, r))
        self._notifications.notify([
            NewNotification(user_id=r, team_id=task.team_id, type=kind, actor_id=actor_id, created_at=now,
                            task_id=task.id, task_status=task.status if kind is NotificationType.TASK_STATUS_CHANGED else None)
            for r in targets
        ])


def _is_assignee(task: Task, user_id: int) -> bool:
    return task.assignee is not None and task.assignee.id == user_id
