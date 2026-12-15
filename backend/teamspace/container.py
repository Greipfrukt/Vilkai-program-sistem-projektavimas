from dataclasses import dataclass, field

from django.conf import settings

from .infrastructure import repositories as repos
from .infrastructure.adapters import (
    Argon2PasswordHasher,
    ConsoleEmailSender,
    JwtAccessTokenIssuer,
    MemoryRateLimiter,
    ProfanityNameFilter,
    SmtpEmailSender,
    SystemClock,
)
from .infrastructure.realtime.broker import AfterCommitPublisher, MemoryBroker, RedisBroker
from .infrastructure.realtime.hub import ConnectionHub
from .services.access import TeamAccessService
from .services.auth import AuthService
from .services.channels import ChannelService
from .services.messages import MentionService, MessageService, PinService
from .services.notifications import NotificationService
from .services.permissions import PermissionService
from .services.reactions import ReactionService
from .services.system_messages import SystemMessageService
from .services.tasks import TaskService
from .services.teams import InviteService, MemberService, TeamService
from .services.unread import ReadStateService, SearchService
from .services.users import PresenceService, ProfileService, RealtimeService


@dataclass
class Container:
    email: object
    broker: MemoryBroker | RedisBroker
    hub: ConnectionHub = field(default_factory=ConnectionHub)
    limiter: MemoryRateLimiter = field(default_factory=MemoryRateLimiter)
    clock: SystemClock = field(default_factory=SystemClock)

    def __post_init__(self) -> None:
        config = settings.TEAMSPACE
        uow, clock, names = repos.DjangoUnitOfWork(), self.clock, ProfanityNameFilter()
        users, tokens = repos.DjangoUserRepository(), repos.DjangoAuthTokenRepository()
        teams, invites, tasks = repos.DjangoTeamRepository(), repos.DjangoInviteRepository(), repos.DjangoTaskRepository()
        channels, messages = repos.DjangoChannelRepository(), repos.DjangoMessageRepository()
        reactions, notifications = repos.DjangoReactionRepository(), repos.DjangoNotificationRepository()
        read_states = repos.DjangoReadStateRepository()
        events = AfterCommitPublisher(self.broker)

        self.permissions = PermissionService(teams, channels, messages)
        system = SystemMessageService(channels, messages, events, clock)
        self.notifications = NotificationService(notifications, channels, self.permissions, events, uow, clock)
        access = TeamAccessService(teams, channels, messages, read_states, notifications, tasks, system,
                                   self.notifications, events, clock)
        self.auth = AuthService(users, tokens, Argon2PasswordHasher(), JwtAccessTokenIssuer(config["JWT_SECRET"], clock),
                                self.email, self.limiter, uow, clock, names, config["APP_URL"], events)
        self.presence = PresenceService(self.hub, teams, users, self.permissions, events)
        self.profile = ProfileService(users, teams, self.presence, events, uow, names)
        self.realtime = RealtimeService(users, teams, channels, self.permissions, clock)
        self.teams = TeamService(teams, channels, read_states, self.permissions, events, uow, clock)
        self.members = MemberService(teams, users, access, self.permissions, system, events, self.email, uow, clock)
        self.invites = InviteService(teams, invites, users, channels, access, self.permissions, system, self.hub,
                                     events, self.limiter, uow, clock)
        self.tasks = TaskService(tasks, teams, users, self.permissions, system, self.notifications, events, uow, clock)
        self.channels = ChannelService(channels, teams, messages, read_states, self.permissions, events, uow, clock)
        self.mentions = MentionService(messages, users, self.permissions, clock)
        self.messages = MessageService(messages, self.permissions, self.mentions, self.notifications, users, events,
                                       self.limiter, uow, clock)
        self.pins = PinService(messages, self.permissions, users, events, uow, clock)
        self.reactions = ReactionService(reactions, messages, users, self.permissions, events, uow, clock)
        self.read_states = ReadStateService(read_states, channels, messages, self.permissions, events, uow, clock)
        self.search = SearchService(messages, channels, self.permissions)

    @classmethod
    def from_settings(cls) -> "Container":
        config = settings.TEAMSPACE
        if config["EMAIL_BACKEND"] == "smtp":
            email = SmtpEmailSender(config["SMTP_HOST"], config["SMTP_PORT"], config["SMTP_USER"],
                                    config["SMTP_PASSWORD"], config["EMAIL_FROM"])
        else:
            email = ConsoleEmailSender()
        broker = RedisBroker(config["REDIS_URL"]) if config["REDIS_URL"] else MemoryBroker()
        return cls(email=email, broker=broker)
