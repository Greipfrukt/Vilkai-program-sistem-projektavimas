from dataclasses import dataclass, field
from datetime import date, datetime

from .enums import (
    Availability,
    ChannelType,
    DateFormat,
    MentionType,
    MessageType,
    NotificationType,
    Role,
    TaskStatus,
    TimeFormat,
)


@dataclass(slots=True)
class UserRef:
    id: int
    tag: str
    display_name: str


@dataclass(slots=True)
class User:
    id: int | None
    email: str
    tag: str
    display_name: str
    password_hash: str
    created_at: datetime
    email_verified_at: datetime | None = None
    last_seen_at: datetime | None = None
    availability: Availability | None = None
    date_format: DateFormat = DateFormat.AUTO
    time_format: TimeFormat = TimeFormat.AUTO
    time_zone: str | None = None

    @property
    def ref(self) -> UserRef:
        assert self.id is not None
        return UserRef(self.id, self.tag, self.display_name)


@dataclass(slots=True)
class StoredToken:
    id: int
    user_id: int
    expires_at: datetime
    used_or_revoked_at: datetime | None
    session_id: str = ""


@dataclass(slots=True)
class Team:
    id: int | None
    name: str
    owner_id: int
    created_at: datetime
    updated_at: datetime


@dataclass(slots=True)
class Membership:
    team_id: int
    user_id: int
    role: Role
    joined_at: datetime


@dataclass(slots=True)
class Member:
    user: UserRef
    role: Role
    joined_at: datetime
    availability: Availability | None = None


@dataclass(slots=True)
class TeamSummary:
    team: Team
    my_role: Role
    member_count: int
    general_channel_id: int


@dataclass(slots=True)
class Invite:
    id: int | None
    team_id: int
    code: str
    created_by: UserRef
    created_at: datetime
    expires_at: datetime
    revoked_at: datetime | None = None


@dataclass(slots=True)
class Task:
    id: int | None
    team_id: int
    title: str
    description: str
    status: TaskStatus
    created_by: UserRef
    created_at: datetime
    updated_at: datetime
    assignee: UserRef | None = None
    due_date: date | None = None
    review_comment: str | None = None
    completed_at: datetime | None = None


@dataclass(slots=True)
class Channel:
    id: int | None
    team_id: int
    name: str
    type: ChannelType
    is_default: bool
    created_at: datetime
    created_by_id: int
    is_member: bool | None = None

    @property
    def group(self) -> str:
        return f"channel-{self.id}"


@dataclass(slots=True)
class Message:
    id: int | None
    channel_id: int
    type: MessageType
    author: UserRef | None
    content: str | None
    created_at: datetime
    client_message_id: str | None = None
    parent_id: int | None = None
    edit_count: int = 0
    edited_at: datetime | None = None
    deleted_at: datetime | None = None
    pinned_at: datetime | None = None
    pinned_by: UserRef | None = None

    @property
    def is_deleted(self) -> bool:
        return self.deleted_at is not None


@dataclass(slots=True)
class TextRange:
    start: int
    length: int


@dataclass(slots=True)
class MentionView:
    type: MentionType
    user: UserRef | None
    ranges: list[TextRange]


@dataclass(slots=True)
class ReactionSummary:
    emoji: str
    count: int
    reacted_by_me: bool


@dataclass(slots=True)
class ParentPreview:
    id: int
    author: UserRef | None
    preview: str | None
    is_deleted: bool


@dataclass(slots=True)
class MessageView:
    message: Message
    parent: ParentPreview | None = None
    reactions: list[ReactionSummary] = field(default_factory=list)
    mentions: list[MentionView] = field(default_factory=list)


@dataclass(slots=True)
class PinnedSummary:
    id: int
    author: UserRef | None
    preview: str
    created_at: datetime


@dataclass(slots=True)
class Pin:
    message: PinnedSummary
    channel_id: int
    pinned_by: UserRef | None
    pinned_at: datetime


@dataclass(slots=True)
class ReadState:
    user_id: int
    channel_id: int
    last_read_message_id: int | None
    last_read_at: datetime


@dataclass(slots=True)
class UnreadChannel:
    channel_id: int
    unread_count: int
    last_read_message_id: int | None
    last_read_at: datetime
    first_unread_message_id: int | None


@dataclass(slots=True)
class NewNotification:
    user_id: int
    team_id: int
    type: NotificationType
    actor_id: int | None
    created_at: datetime
    channel_id: int | None = None
    message_id: int | None = None
    task_id: int | None = None
    task_status: TaskStatus | None = None


@dataclass(slots=True)
class NotificationItem:
    id: int
    user_id: int
    team_id: int
    type: NotificationType
    actor: UserRef | None
    channel_id: int | None
    message_id: int | None
    task_id: int | None
    task_status: TaskStatus | None
    preview: str | None
    is_read: bool
    read_at: datetime | None
    created_at: datetime


@dataclass(slots=True)
class SearchHit:
    message: Message
    channel: Channel
    highlights: list[TextRange]


@dataclass(slots=True)
class Page[T]:
    items: list[T]
    next_cursor: str | None = None
    prev_cursor: str | None = None


@dataclass(slots=True)
class PresenceEntry:
    user: UserRef
    availability: Availability | None
