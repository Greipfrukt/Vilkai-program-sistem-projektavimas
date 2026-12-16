import { useMutation, useQueryClient } from "@tanstack/react-query";
import { Plus } from "lucide-react";
import { useState, type FormEvent } from "react";
import { useSearchParams } from "react-router-dom";
import { ApiError, api, unwrap, type Member, type Task, type TaskStatus } from "../api/client";
import { ErrorText, Field, Hint, Modal, StatusBadge } from "../components/ui";
import { useMe } from "../hooks/auth";
import { keys, useMembers, useTasks } from "../hooks/queries";
import { useTeamContext } from "../hooks/team";
import { formatDate, formatDateTime, formatShortDate } from "../lib/format";

const COLUMNS: TaskStatus[] = ["OPEN", "IN_PROGRESS", "PENDING_REVIEW", "DONE"];

function useTaskMutation(teamId: number, onDone?: () => void) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (run: () => Promise<Task | void>) => run(),
    onSuccess: (task) => {
      if (task) client.setQueryData<Task[]>(keys.tasks(teamId), (tasks) => tasks?.map((t) => (t.id === task.id ? task : t)));
      else client.invalidateQueries({ queryKey: keys.tasks(teamId) });
      onDone?.();
    },
    onError: (error) => {
      if (error instanceof ApiError && error.code === "INVALID_STATUS_TRANSITION") client.invalidateQueries({ queryKey: keys.tasks(teamId) });
    },
  });
}

function TaskForm({ teamId, task, members, onClose }: { teamId: number; task?: Task; members: Member[]; onClose: () => void }) {
  const client = useQueryClient();
  const { isOwner } = useTeamContext();
  const assignable = members.filter((m) => isOwner || m.role === "MEMBER");
  const [title, setTitle] = useState(task?.title ?? "");
  const [description, setDescription] = useState(task?.description ?? "");
  const [dueDate, setDueDate] = useState(task?.dueDate ?? "");
  const [assigneeId, setAssigneeId] = useState("");
  const save = useMutation({
    mutationFn: () =>
      task
        ? unwrap(api.PATCH("/tasks/{taskId}", { params: { path: { taskId: task.id! } }, body: { title, description, dueDate: dueDate || null } }))
        : unwrap(
            api.POST("/teams/{teamId}/tasks", {
              params: { path: { teamId } },
              body: { title, description, dueDate: dueDate || undefined, assigneeId: assigneeId ? Number(assigneeId) : undefined },
            }),
          ),
    onSuccess: () => {
      client.invalidateQueries({ queryKey: keys.tasks(teamId) });
      onClose();
    },
  });
  const submit = (event: FormEvent) => {
    event.preventDefault();
    save.mutate();
  };
  return (
    <Modal title={task ? "Edit task" : "New task"} onClose={onClose}>
      <form onSubmit={submit}>
        <Field label="Title">
          <input className="input" value={title} onChange={(e) => setTitle(e.target.value)} maxLength={120} required autoFocus />
        </Field>
        <Field label="Description">
          <textarea className="input" value={description} onChange={(e) => setDescription(e.target.value)} maxLength={2000} rows={4} />
        </Field>
        <Field label="Due date">
          <input className="input" type="date" value={dueDate} onChange={(e) => setDueDate(e.target.value)} />
        </Field>
        {!task && (
          <Field label="Assignee (optional)">
            <select className="input" value={assigneeId} onChange={(e) => setAssigneeId(e.target.value)}>
              <option value="">Unassigned</option>
              {assignable.map((m) => (
                <option key={m.id} value={m.id}>
                  {m.displayName} (@{m.tag})
                </option>
              ))}
            </select>
          </Field>
        )}
        <button className="btn-primary" disabled={save.isPending}>
          Save
        </button>
        <ErrorText error={save.error} />
      </form>
    </Modal>
  );
}

function TaskDialog({ task, members, onClose }: { task: Task; members: Member[]; onClose: () => void }) {
  const { team, isManager } = useTeamContext();
  const me = useMe();
  const teamId = team.id!;
  const taskId = task.id!;
  const mutation = useTaskMutation(teamId);
  const [comment, setComment] = useState("");
  const [editing, setEditing] = useState(false);
  const isOwner = team.myRole === "OWNER";
  const canManage = isOwner || (team.myRole === "ADMIN" && task.createdBy?.id === me.id);
  // Spec 5.2 "Abandon": the assignee cannot unassign themselves; they ask an Owner or Admin.
  const canUnassign = canManage && task.assignee?.id !== me.id;
  const isAssignee = task.assignee?.id === me.id;
  const assignable = members.filter((m) => isOwner || m.role === "MEMBER");

  const status = (value: TaskStatus, reviewComment?: string) =>
    mutation.mutate(() => unwrap(api.POST("/tasks/{taskId}/status", { params: { path: { taskId } }, body: { status: value, comment: reviewComment } })));
  const assign = (assigneeId: number | null) =>
    mutation.mutate(() => unwrap(api.PATCH("/tasks/{taskId}/assignee", { params: { path: { taskId } }, body: { assigneeId } })));
  const take = () => mutation.mutate(() => unwrap(api.POST("/tasks/{taskId}/take", { params: { path: { taskId } } })));
  const remove = () =>
    mutation.mutate(async () => {
      await unwrap(api.DELETE("/tasks/{taskId}", { params: { path: { taskId } } }));
      onClose();
    });

  if (editing) return <TaskForm teamId={teamId} task={task} members={members} onClose={() => setEditing(false)} />;

  return (
    <Modal title={task.title ?? "Task"} onClose={onClose}>
      <dl className="mb-3 grid grid-cols-3 gap-y-1 text-body">
        <dt className="text-muted">Status</dt>
        <dd className="col-span-2"><StatusBadge status={task.status ?? "OPEN"} /></dd>
        <dt className="text-muted">Assignee</dt>
        <dd className="col-span-2">{task.assignee ? `${task.assignee.displayName} (@${task.assignee.tag})` : "Unassigned"}</dd>
        <dt className="text-muted">Due</dt>
        <dd className="col-span-2">{task.dueDate ? formatDate(task.dueDate, me) : "No due date"}</dd>
        <dt className="text-muted">Created by</dt>
        <dd className="col-span-2">{task.createdBy?.displayName}</dd>
        <dt className="text-muted">Updated</dt>
        <dd className="col-span-2">{formatDateTime(task.updatedAt!, me)}</dd>
      </dl>
      {task.description && <p className="mb-3 whitespace-pre-wrap rounded-control border border-line px-3 py-2">{task.description}</p>}
      {task.reviewComment && <p className="notice mb-3">Review comment: {task.reviewComment}</p>}
      <div className="flex flex-wrap gap-2">
        {task.status === "OPEN" && !task.assignee && (
          <button className="btn-primary" onClick={take}>
            Take task
          </button>
        )}
        {task.status === "OPEN" && task.assignee && (isAssignee || isManager) && (
          <button className="btn-primary" onClick={() => status("IN_PROGRESS")}>
            Start
          </button>
        )}
        {task.status === "IN_PROGRESS" && (isAssignee || isManager) && (
          <button className="btn-primary" onClick={() => status("PENDING_REVIEW")}>
            Submit for review
          </button>
        )}
        {task.status === "PENDING_REVIEW" && isManager && (
          <button className="btn-primary" onClick={() => status("DONE")}>
            Approve
          </button>
        )}
        {canUnassign && task.status !== "DONE" && task.status !== "OPEN" && (
          <button className="btn-secondary" onClick={() => status("OPEN")}>
            Move to Open and unassign
          </button>
        )}
        {canManage && task.status !== "DONE" && (
          <button className="btn-secondary" onClick={() => setEditing(true)}>
            Edit
          </button>
        )}
        {canManage && (
          <button className="btn-danger" onClick={remove}>
            Delete
          </button>
        )}
      </div>
      {task.status === "PENDING_REVIEW" && isManager && (
        <div className="mt-3 flex gap-2">
          <input className="input" placeholder="What needs to change?" value={comment} onChange={(e) => setComment(e.target.value)} maxLength={1000} />
          <button className="btn-secondary whitespace-nowrap" disabled={!comment.trim()} onClick={() => status("IN_PROGRESS", comment)}>
            Return
          </button>
        </div>
      )}
      {canManage && task.status !== "DONE" && (
        <div className="mt-4">
          <Field label="Assign to">
            <select className="input" value={task.assignee?.id ?? ""} onChange={(e) => assign(e.target.value ? Number(e.target.value) : null)}>
              <option value="" disabled={!canUnassign}>
                Unassigned
              </option>
              {assignable.map((m) => (
                <option key={m.id} value={m.id}>
                  {m.displayName} (@{m.tag})
                </option>
              ))}
            </select>
          </Field>
        </div>
      )}
      <ErrorText error={mutation.error} />
    </Modal>
  );
}

type Filter = "all" | "mine" | "open";

const FILTERS: Record<Filter, { label: string; hint: string; keep: (me: number) => (task: Task) => boolean }> = {
  all: { label: "All", hint: "Every task of the team", keep: () => () => true },
  mine: { label: "Assigned to me", hint: "Tasks assigned to you", keep: (me) => (task) => task.assignee?.id === me },
  open: { label: "Open", hint: "Open tasks nobody has taken yet", keep: () => (task) => task.status === "OPEN" && !task.assignee },
};

export default function TaskBoardPage() {
  const { team, isManager } = useTeamContext();
  const me = useMe();
  const teamId = team.id!;
  const { data: tasks = [], isLoading } = useTasks(teamId);
  const { data: members = [] } = useMembers(teamId);
  const [params, setParams] = useSearchParams();
  const [creating, setCreating] = useState(false);
  const [filter, setFilter] = useState<Filter>("all");
  const openId = Number(params.get("task")) || null;
  const open = tasks.find((t) => t.id === openId);
  const visible = tasks.filter(FILTERS[filter].keep(me.id!));

  return (
    <div className="flex h-full flex-col page overflow-y-auto lg:overflow-hidden">
      <div className="mb-4 flex flex-wrap items-center gap-3">
        <h1 className="page-title">Task board</h1>
        <div className="flex gap-1" role="group" aria-label="Filter tasks">
          {(Object.keys(FILTERS) as Filter[]).map((key) => (
            <button
              key={key}
              className="nav-item"
              aria-pressed={filter === key}
              title={FILTERS[key].hint}
              onClick={() => setFilter(key)}
            >
              {FILTERS[key].label}
            </button>
          ))}
        </div>
        {isManager && (
          <button className="btn-primary ml-auto" onClick={() => setCreating(true)}>
            <Plus size={16} /> New task
          </button>
        )}
      </div>
      {isLoading && <Hint className="mb-3" />}
      <div className="grid gap-3 sm:grid-cols-2 lg:min-h-0 lg:flex-1 lg:grid-cols-4">
        {COLUMNS.map((column) => (
          <section key={column} className="flex flex-col rounded-panel bg-canvas p-3 lg:min-h-0">
            <h2 className="mb-3 text-body font-medium">
              <StatusBadge status={column} /> <span className="font-normal text-muted">({visible.filter((t) => t.status === column).length})</span>
            </h2>
            <div className="flex flex-col gap-2 overflow-y-auto p-0.5">
              {!isLoading && !visible.some((t) => t.status === column) && <Hint>No tasks</Hint>}
              {visible
                .filter((t) => t.status === column)
                .map((task) => (
                  <button key={task.id} className="card p-3 text-left hover:border-accent" onClick={() => setParams({ task: String(task.id) })}>
                    <div className="text-body font-medium">{task.title}</div>
                    <div className="mt-1 flex justify-between gap-2 caption">
                      <span className="truncate">{task.assignee ? `@${task.assignee.tag}` : "Unassigned"}</span>
                      {task.dueDate && <span className="shrink-0">{formatShortDate(task.dueDate, me)}</span>}
                    </div>
                  </button>
                ))}
            </div>
          </section>
        ))}
      </div>
      {creating && <TaskForm teamId={teamId} members={members} onClose={() => setCreating(false)} />}
      {open && <TaskDialog task={open} members={members} onClose={() => setParams({})} />}
    </div>
  );
}
