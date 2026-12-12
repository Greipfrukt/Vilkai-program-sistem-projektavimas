from datetime import timedelta

from teamspace.services.auth import FAILED_LOGIN_LIMIT_PER_CLIENT, REFRESH_REUSE_GRACE


def test_concurrent_refresh_does_not_log_the_user_out(api, client):
    """Two tabs refreshing with the same token at once: one wins, the other is rejected, nobody is logged out."""
    user = api.user("pijus")
    first = client.post("/auth/refresh", json={"refreshToken": user["refresh"]})
    assert first.status_code == 200
    duplicate = client.post("/auth/refresh", json={"refreshToken": user["refresh"]})
    assert duplicate.status_code == 401
    assert duplicate.json()["error"]["code"] == "INVALID_REFRESH_TOKEN"
    still_valid = client.post("/auth/refresh", json={"refreshToken": first.json()["refreshToken"]})
    assert still_valid.status_code == 200


def test_refresh_reuse_after_grace_window_revokes_every_session(api, client, container, monkeypatch):
    """Real token theft (reuse long after rotation) must still revoke all of the user's refresh tokens."""
    user = api.user("pijus")
    rotated = client.post("/auth/refresh", json={"refreshToken": user["refresh"]}).json()["refreshToken"]
    other_login = client.post("/auth/login", json={"email": "pijus@example.com", "password": "password123"})
    other_session = other_login.json()["refreshToken"]
    later = container.clock.now() + REFRESH_REUSE_GRACE + timedelta(seconds=1)
    monkeypatch.setattr(container.clock, "now", lambda: later)
    assert client.post("/auth/refresh", json={"refreshToken": user["refresh"]}).status_code == 401
    assert client.post("/auth/refresh", json={"refreshToken": rotated}).status_code == 401
    assert client.post("/auth/refresh", json={"refreshToken": other_session}).status_code == 401


def test_logout_then_refresh_is_rejected(api, client):
    user = api.user("pijus")
    assert client.post("/auth/logout", headers=user["headers"], json={"refreshToken": user["refresh"]}).status_code == 204
    assert client.post("/auth/refresh", json={"refreshToken": user["refresh"]}).status_code == 401


def test_failed_logins_are_limited_per_client_across_emails(client):
    limit = FAILED_LOGIN_LIMIT_PER_CLIENT[0]
    for i in range(limit):
        response = client.post("/auth/login", json={"email": f"nobody{i}@example.com", "password": "wrongpass1"})
        assert response.status_code == 401, i
    blocked = client.post("/auth/login", json={"email": "someone-else@example.com", "password": "wrongpass1"})
    assert blocked.status_code == 429
    assert int(blocked.headers["Retry-After"]) > 0


def test_failed_logins_are_still_limited_per_email(api, client):
    api.user("pijus")
    for _ in range(10):
        client.post("/auth/login", json={"email": "Pijus@example.com", "password": "wrongpass1"})
    blocked = client.post("/auth/login", json={"email": "pijus@example.com", "password": "password123"})
    assert blocked.status_code == 429


def test_successful_logins_do_not_count_towards_the_client_limit(api, client):
    api.user("pijus")
    for _ in range(FAILED_LOGIN_LIMIT_PER_CLIENT[0] + 5):
        assert client.post("/auth/login", json={"email": "pijus@example.com", "password": "password123"}).status_code == 200
