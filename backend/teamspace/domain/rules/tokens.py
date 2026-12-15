import hashlib
import secrets


def new_secret() -> tuple[str, str]:
    token = secrets.token_urlsafe(32)
    return token, hash_secret(token)


def new_session_id() -> str:
    return secrets.token_hex(8)


def hash_secret(token: str) -> str:
    return hashlib.sha256(token.encode()).hexdigest()
