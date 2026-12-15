from __future__ import annotations

from dataclasses import dataclass
from datetime import datetime, timedelta

from ..domain import errors
from ..domain.entities import User
from ..domain.ports import (
    AccessTokenIssuer,
    AuthTokenRepository,
    Clock,
    EmailSender,
    EventPublisher,
    PasswordHasher,
    RateLimiter,
    UnitOfWork,
    UserRepository,
)
from ..domain.rules.names import (
    RESERVED_TAGS,
    NameFilter,
    check_tag,
    clean_display_name,
    is_valid_tag_format,
    normalize_tag,
)
from ..domain.rules.tokens import hash_secret, new_secret, new_session_id

VERIFICATION_TTL = timedelta(hours=24)
REFRESH_TTL = timedelta(days=30)
UNVERIFIED_TTL = timedelta(days=7)
FAILED_LOGIN_LIMIT = (10, 600)
# Per client address, across all emails. Higher than the per-email limit so that many students behind one
# university or dormitory address are not locked out, but low enough to stop password spraying.
FAILED_LOGIN_LIMIT_PER_CLIENT = (50, 600)
# A refresh token reused this soon after it was rotated is almost always a second tab refreshing at the same
# moment, not a stolen token: that request is rejected without revoking the user's other sessions.
REFRESH_REUSE_GRACE = timedelta(seconds=30)
RESEND_LIMIT = (3, 3600)


@dataclass(slots=True)
class Session:
    user: User
    access_token: str
    access_token_expires_at: datetime
    refresh_token: str


class AuthService:
    def __init__(self, users: UserRepository, tokens: AuthTokenRepository, hasher: PasswordHasher,
                 access_tokens: AccessTokenIssuer, email: EmailSender, limiter: RateLimiter, uow: UnitOfWork,
                 clock: Clock, names: NameFilter, app_url: str, events: EventPublisher) -> None:
        self._users = users
        self._tokens = tokens
        self._hasher = hasher
        self._access = access_tokens
        self._email = email
        self._events = events
        self._limiter = limiter
        self._uow = uow
        self._clock = clock
        self._names = names
        self._app_url = app_url.rstrip("/")

    def register(self, email: str, tag: str, display_name: str | None, password: str) -> User:
        email = email.strip()
        tag = normalize_tag(tag)
        check_tag(tag, self._names)
        name = clean_display_name(display_name if display_name and display_name.strip() else tag, self._names)
        with self._uow.atomic():
            if self._users.email_exists(email):
                raise errors.EmailTaken()
            if self._users.tag_exists(tag):
                raise errors.TagTaken()
            user = self._users.add(User(
                id=None, email=email, tag=tag, display_name=name,
                password_hash=self._hasher.hash(password), created_at=self._clock.now(),
            ))
            self._send_verification(user)
        return user

    def tag_available(self, tag: str) -> bool:
        tag = normalize_tag(tag)
        if not is_valid_tag_format(tag):
            raise errors.ValidationFailed("tag", "Use 3-32 characters: a-z, 0-9, _ and .")
        return tag not in RESERVED_TAGS and self._names.is_allowed(tag) and not self._users.tag_exists(tag)

    def verify_email(self, token: str) -> Session:
        now = self._clock.now()
        with self._uow.atomic():
            stored = self._tokens.find_verification(hash_secret(token))
            if stored is None or stored.used_or_revoked_at is not None:
                raise errors.InvalidVerificationToken()
            if stored.expires_at <= now:
                raise errors.VerificationTokenExpired()
            user = self._users.get(stored.user_id)
            if user is None:
                raise errors.InvalidVerificationToken()
            self._tokens.use_verification(stored.id, now)
            user.email_verified_at = user.email_verified_at or now
            return self._open_session(user)

    def resend_verification(self, email: str) -> None:
        key = f"resend:{email.strip().lower()}"
        if (retry := self._limiter.retry_after(key, *RESEND_LIMIT)) is not None:
            raise errors.TooManyRequests(retry_after=retry)
        self._limiter.hit(key, RESEND_LIMIT[1])
        with self._uow.atomic():
            user = self._users.get_by_email(email.strip())
            if user is None or user.email_verified_at is not None:
                return
            self._tokens.invalidate_verifications(user.id, self._clock.now())
            self._send_verification(user)

    def login(self, email: str, password: str, client: str | None = None) -> Session:
        limits = [(f"login:{email.strip().lower()}", FAILED_LOGIN_LIMIT)]
        if client:
            limits.append((f"login-client:{client}", FAILED_LOGIN_LIMIT_PER_CLIENT))
        for key, (limit, window) in limits:
            if (retry := self._limiter.retry_after(key, limit, window)) is not None:
                raise errors.TooManyRequests(retry_after=retry)
        user = self._users.get_by_email(email.strip())
        if user is None or not self._hasher.verify(password, user.password_hash):
            for key, (_, window) in limits:
                self._limiter.hit(key, window)
            raise errors.InvalidCredentials()
        if user.email_verified_at is None:
            raise errors.EmailNotVerified()
        with self._uow.atomic():
            return self._open_session(user)

    def refresh(self, refresh_token: str | None) -> Session:
        if not refresh_token:
            raise errors.InvalidRefreshToken()
        now = self._clock.now()
        with self._uow.atomic():
            stored = self._tokens.find_refresh(hash_secret(refresh_token))
            if stored is None:
                raise errors.InvalidRefreshToken()
            user = self._users.get(stored.user_id)
            if stored.used_or_revoked_at is None and stored.expires_at > now and user is not None:
                self._tokens.revoke_refresh(stored.id, now)
                return self._open_session(user, stored.session_id)
            revoked_at = stored.used_or_revoked_at
            if revoked_at is not None and now - revoked_at > REFRESH_REUSE_GRACE:
                self._tokens.revoke_all_refresh(stored.user_id, now)
                self._events.revoke_sessions(stored.user_id, None)
        raise errors.InvalidRefreshToken()

    def logout(self, user_id: int, refresh_token: str | None) -> None:
        if not refresh_token:
            return
        with self._uow.atomic():
            stored = self._tokens.find_refresh(hash_secret(refresh_token))
            if stored is not None and stored.user_id == user_id and stored.used_or_revoked_at is None:
                self._tokens.revoke_refresh(stored.id, self._clock.now())
                # Spec 7.1: the session's open WebSockets close with 4401. Tokens issued before sessions existed
                # carry no session id, so then every connection of the user is closed (others reconnect).
                self._events.revoke_sessions(user_id, stored.session_id or None)

    def authenticate(self, access_token: str) -> User:
        claims = self._access.decode(access_token)
        user = self._users.get(int(claims["sub"]))
        if user is None or user.email_verified_at is None:
            raise errors.Unauthorized()
        return user

    def claims(self, access_token: str) -> dict:
        return self._access.decode(access_token)

    def delete_unverified(self) -> int:
        return self._users.delete_unverified_created_before(self._clock.now() - UNVERIFIED_TTL)

    def _open_session(self, user: User, session_id: str = "") -> Session:
        now = self._clock.now()
        user.last_seen_at = now
        self._users.save(user)
        session_id = session_id or new_session_id()
        refresh, refresh_hash = new_secret()
        self._tokens.add_refresh(user.id, refresh_hash, now + REFRESH_TTL, now, session_id)
        access, expires_at = self._access.issue(user, session_id)
        return Session(user, access, expires_at, refresh)

    def _send_verification(self, user: User) -> None:
        now = self._clock.now()
        token, token_hash = new_secret()
        self._tokens.add_verification(user.id, token_hash, now + VERIFICATION_TTL, now)
        link = f"{self._app_url}/verify-email?token={token}"
        body = f"Hi {user.display_name},\n\nOpen this link to confirm your email (valid for 24 hours):\n{link}\n"
        self._uow.after_commit(lambda: self._email.send(user.email, "Confirm your TeamSpace email", body))
