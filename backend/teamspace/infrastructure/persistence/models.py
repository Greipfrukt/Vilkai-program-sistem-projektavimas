from django.contrib.postgres.indexes import GinIndex
from django.db import models
from django.db.models import F, Q, UniqueConstraint
from django.db.models.functions import Lower

from . import lookups  # noqa: F401  (registers the ilike_contains lookup)


class User(models.Model):
    email = models.CharField(max_length=254)
    tag = models.CharField(max_length=32, unique=True)
    display_name = models.CharField(max_length=32)
    password_hash = models.CharField(max_length=256)
    email_verified_at = models.DateTimeField(null=True)
    last_seen_at = models.DateTimeField(null=True)
    availability = models.CharField(max_length=16, null=True)
    date_format = models.CharField(max_length=8, default="AUTO")
    time_format = models.CharField(max_length=8, default="AUTO")
    time_zone = models.CharField(max_length=64, null=True)
    created_at = models.DateTimeField()

    class Meta:
        db_table = "users"
        constraints = [UniqueConstraint(Lower("email"), name="users_email_lower_uniq")]

    def __str__(self) -> str:
        return f"@{self.tag}"


class EmailVerificationToken(models.Model):
    user = models.ForeignKey(User, on_delete=models.CASCADE, related_name="+")
    token_hash = models.CharField(max_length=128, unique=True)
    expires_at = models.DateTimeField()
    used_at = models.DateTimeField(null=True)
    created_at = models.DateTimeField()

    class Meta:
        db_table = "email_verification_tokens"


class RefreshToken(models.Model):
    user = models.ForeignKey(User, on_delete=models.CASCADE, related_name="+")
    token_hash = models.CharField(max_length=128, unique=True)
    # One login session: kept when the token is rotated, so revoking it can close that session's WebSockets.
    session_id = models.CharField(max_length=32, default="")
    expires_at = models.DateTimeField()
    revoked_at = models.DateTimeField(null=True)
    created_at = models.DateTimeField()

    class Meta:
        db_table = "refresh_tokens"


class Team(models.Model):
    name = models.CharField(max_length=64)
    owner = models.ForeignKey(User, on_delete=models.RESTRICT, related_name="+")
    created_at = models.DateTimeField()
    updated_at = models.DateTimeField()

    class Meta:
        db_table = "teams"

    def __str__(self) -> str:
        return self.name


class TeamMember(models.Model):
    team = models.ForeignKey(Team, on_delete=models.CASCADE, related_name="members")
    user = models.ForeignKey(User, on_delete=models.CASCADE, related_name="memberships")
    role = models.CharField(max_length=8)
    joined_at = models.DateTimeField()

    class Meta:
        db_table = "team_members"
        constraints = [
            UniqueConstraint(fields=["team", "user"], name="team_members_team_user_uniq"),
            UniqueConstraint(fields=["team"], condition=Q(role="OWNER"), name="team_members_one_owner"),
        ]


class Invite(models.Model):
    team = models.ForeignKey(Team, on_delete=models.CASCADE, related_name="+")
    code = models.CharField(max_length=8, unique=True)
    created_by = models.ForeignKey(User, on_delete=models.RESTRICT, related_name="+")
    created_at = models.DateTimeField()
    expires_at = models.DateTimeField()
    revoked_at = models.DateTimeField(null=True)

    class Meta:
        db_table = "invites"
        indexes = [models.Index(fields=["team", "expires_at"])]


class Task(models.Model):
    team = models.ForeignKey(Team, on_delete=models.CASCADE, related_name="+")
    title = models.CharField(max_length=120)
    description = models.CharField(max_length=2000, default="", blank=True)
    status = models.CharField(max_length=16)
    created_by = models.ForeignKey(User, on_delete=models.RESTRICT, related_name="+")
    assignee = models.ForeignKey(User, on_delete=models.SET_NULL, null=True, related_name="+")
    due_date = models.DateField(null=True)
    review_comment = models.CharField(max_length=1000, null=True)
    created_at = models.DateTimeField()
    updated_at = models.DateTimeField()
    completed_at = models.DateTimeField(null=True)

    class Meta:
        db_table = "tasks"
        indexes = [
            models.Index(F("team"), F("status"), F("updated_at").desc(), name="tasks_team_status_updated"),
            models.Index(fields=["assignee", "due_date"]),
        ]


class Channel(models.Model):
    team = models.ForeignKey(Team, on_delete=models.CASCADE, related_name="+")
    name = models.CharField(max_length=50)
    type = models.CharField(max_length=8)
    is_default = models.BooleanField(default=False)
    created_at = models.DateTimeField()
    created_by = models.ForeignKey(User, on_delete=models.RESTRICT, related_name="+")

    class Meta:
        db_table = "channels"
        constraints = [
            UniqueConstraint(F("team"), Lower("name"), name="channels_team_name_uniq"),
            UniqueConstraint(fields=["team"], condition=Q(is_default=True), name="channels_one_default"),
        ]


class ChannelMember(models.Model):
    channel = models.ForeignKey(Channel, on_delete=models.CASCADE, related_name="+")
    user = models.ForeignKey(User, on_delete=models.CASCADE, related_name="+")
    created_at = models.DateTimeField()

    class Meta:
        db_table = "channel_members"
        constraints = [UniqueConstraint(fields=["channel", "user"], name="channel_members_uniq")]


class Message(models.Model):
    channel = models.ForeignKey(Channel, on_delete=models.CASCADE, related_name="+")
    type = models.CharField(max_length=8)
    author = models.ForeignKey(User, on_delete=models.RESTRICT, null=True, related_name="+")
    content = models.TextField(null=True)
    client_message_id = models.CharField(max_length=64, null=True)
    parent = models.ForeignKey("self", on_delete=models.RESTRICT, null=True, related_name="+")
    edit_count = models.SmallIntegerField(default=0)
    edited_at = models.DateTimeField(null=True)
    deleted_at = models.DateTimeField(null=True)
    pinned_at = models.DateTimeField(null=True)
    pinned_by = models.ForeignKey(User, on_delete=models.SET_NULL, null=True, related_name="+")
    created_at = models.DateTimeField()

    class Meta:
        db_table = "messages"
        indexes = [
            models.Index(fields=["channel", "created_at", "id"]),
            models.Index(
                F("channel"), F("pinned_at").desc(), F("id").desc(),
                condition=Q(pinned_at__isnull=False), name="messages_pins",
            ),
            models.Index(fields=["parent"], condition=Q(parent__isnull=False), name="messages_parent"),
            GinIndex(fields=["content"], opclasses=["gin_trgm_ops"], name="messages_content_trgm"),
        ]
        constraints = [
            UniqueConstraint(
                fields=["author", "client_message_id"],
                condition=Q(client_message_id__isnull=False),
                name="messages_client_id_uniq",
            )
        ]


class ReadState(models.Model):
    user = models.ForeignKey(User, on_delete=models.CASCADE, related_name="+")
    channel = models.ForeignKey(Channel, on_delete=models.CASCADE, related_name="+")
    last_read_message = models.ForeignKey(Message, on_delete=models.SET_NULL, null=True, related_name="+")
    last_read_at = models.DateTimeField()
    updated_at = models.DateTimeField()

    class Meta:
        db_table = "read_states"
        constraints = [UniqueConstraint(fields=["user", "channel"], name="read_states_uniq")]


class Reaction(models.Model):
    message = models.ForeignKey(Message, on_delete=models.CASCADE, related_name="+")
    user = models.ForeignKey(User, on_delete=models.CASCADE, related_name="+")
    emoji = models.CharField(max_length=32)
    created_at = models.DateTimeField()

    class Meta:
        db_table = "reactions"
        constraints = [UniqueConstraint(fields=["message", "user", "emoji"], name="reactions_uniq")]


class Mention(models.Model):
    message = models.ForeignKey(Message, on_delete=models.CASCADE, related_name="+")
    type = models.CharField(max_length=8)
    mentioned_user = models.ForeignKey(User, on_delete=models.CASCADE, null=True, related_name="+")
    ranges = models.JSONField(default=list)
    created_at = models.DateTimeField()

    class Meta:
        db_table = "mentions"
        constraints = [
            UniqueConstraint(fields=["message", "mentioned_user"], name="mentions_user_uniq"),
            UniqueConstraint(fields=["message"], condition=Q(type="CHANNEL"), name="mentions_one_channel"),
        ]


class Notification(models.Model):
    user = models.ForeignKey(User, on_delete=models.CASCADE, related_name="+")
    team = models.ForeignKey(Team, on_delete=models.CASCADE, related_name="+")
    type = models.CharField(max_length=24)
    actor = models.ForeignKey(User, on_delete=models.SET_NULL, null=True, related_name="+")
    channel = models.ForeignKey(Channel, on_delete=models.CASCADE, null=True, related_name="+")
    message = models.ForeignKey(Message, on_delete=models.CASCADE, null=True, related_name="+")
    task = models.ForeignKey(Task, on_delete=models.CASCADE, null=True, related_name="+")
    task_status = models.CharField(max_length=16, null=True)
    is_read = models.BooleanField(default=False)
    read_at = models.DateTimeField(null=True)
    created_at = models.DateTimeField()

    class Meta:
        db_table = "notifications"
        indexes = [
            models.Index(F("user"), F("team"), F("created_at").desc(), F("id").desc(), name="notifications_list"),
            models.Index(fields=["user", "team"], condition=Q(is_read=False), name="notifications_unread"),
        ]
        constraints = [UniqueConstraint(fields=["user", "message"], name="notifications_user_message_uniq")]
