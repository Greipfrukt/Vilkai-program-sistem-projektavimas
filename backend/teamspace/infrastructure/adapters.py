import logging
import smtplib
import threading
import time
from collections import defaultdict, deque
from collections.abc import Iterable
from datetime import UTC, datetime, timedelta
from email.message import EmailMessage
from typing import Any

import jwt
from better_profanity import Profanity
from pwdlib import PasswordHash

from ..domain import errors
from ..domain.entities import User

logger = logging.getLogger("teamspace")
ACCESS_TTL = timedelta(minutes=15)


class SystemClock:
    def now(self) -> datetime:
        moment = datetime.now(UTC)
        return moment.replace(microsecond=moment.microsecond // 1000 * 1000)


class Argon2PasswordHasher:
    def __init__(self) -> None:
        self._hash = PasswordHash.recommended()
        self._dummy = self._hash.hash("timing-equalizer")

    def hash(self, password: str) -> str:
        return self._hash.hash(password)

    def verify(self, password: str, password_hash: str | None) -> bool:
        return self._hash.verify(password, password_hash or self._dummy)


class JwtAccessTokenIssuer:
    def __init__(self, secret: str, clock: SystemClock) -> None:
        self._secret = secret
        self._clock = clock

    def issue(self, user: User, session_id: str) -> tuple[str, datetime]:
        now = self._clock.now()
        expires_at = now + ACCESS_TTL
        # sid ties the token to its login session, so a WebSocket opened with it closes when the session is revoked.
        claims = {"sub": str(user.id), "tag": user.tag, "sid": session_id, "iat": int(now.timestamp()),
                  "exp": int(expires_at.timestamp())}
        return jwt.encode(claims, self._secret, algorithm="HS256"), expires_at

    def decode(self, token: str) -> dict[str, Any]:
        try:
            return jwt.decode(token, self._secret, algorithms=["HS256"], options={"require": ["sub", "exp"]})
        except jwt.ExpiredSignatureError as exc:
            raise errors.TokenExpired() from exc
        except jwt.PyJWTError as exc:
            raise errors.Unauthorized() from exc


class ConsoleEmailSender:
    def __init__(self) -> None:
        self.outbox: list[tuple[str, str, str]] = []

    def send(self, to: str, subject: str, body: str) -> None:
        self.outbox.append((to, subject, body))
        logger.warning("Email to %s: %s\n%s", to, subject, body)


class SmtpEmailSender:
    def __init__(self, host: str, port: int, user: str, password: str, sender: str) -> None:
        self._host, self._port, self._user, self._password, self._sender = host, port, user, password, sender

    def send(self, to: str, subject: str, body: str) -> None:
        message = EmailMessage()
        message["From"], message["To"], message["Subject"] = self._sender, to, subject
        message.set_content(body)
        try:
            with smtplib.SMTP(self._host, self._port, timeout=15) as smtp:
                smtp.starttls()
                smtp.login(self._user, self._password)
                smtp.send_message(message)
        except (smtplib.SMTPException, OSError):
            logger.exception("Sending email to %s failed", to)


class MemoryRateLimiter:
    def __init__(self) -> None:
        self._hits: dict[str, deque[float]] = defaultdict(deque)
        self._lock = threading.Lock()

    def retry_after(self, key: str, limit: int, window_seconds: int) -> int | None:
        with self._lock:
            hits = self._prune(key, window_seconds)
            if len(hits) < limit:
                return None
            return max(1, int(hits[0] + window_seconds - time.monotonic()) + 1)

    def hit(self, key: str, window_seconds: int) -> None:
        with self._lock:
            self._prune(key, window_seconds).append(time.monotonic())

    def _prune(self, key: str, window_seconds: int) -> deque[float]:
        hits = self._hits[key]
        while hits and hits[0] <= time.monotonic() - window_seconds:
            hits.popleft()
        return hits


LOOKALIKES = str.maketrans({"0": "o", "1": "i", "3": "e", "4": "a", "5": "s"})
# Spec 2.1 also checks inside a name. Doing that with the whole word list would block names like
# "michelle" (hell), "hello" or "scrap", so only words that almost never occur innocently are matched inside.
EMBEDDED_WORDS = ("fuck", "fuk", "shit", "cunt", "bitch", "nigg", "faggot", "whore", "slut", "twat", "pussy",
                  "porn", "dildo")


class ProfanityNameFilter:
    def __init__(self, words: Iterable[str] | None = None, embedded: Iterable[str] = EMBEDDED_WORDS) -> None:
        self._profanity = Profanity(list(words) if words is not None else None)
        self._embedded = tuple(embedded)

    def is_allowed(self, name: str) -> bool:
        if self._profanity.contains_profanity(name):
            return False
        letters = "".join(char for char in name.lower().translate(LOOKALIKES) if char.isalpha())
        return not any(word in letters for word in self._embedded)
