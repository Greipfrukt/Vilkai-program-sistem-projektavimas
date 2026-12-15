from datetime import timedelta


def test_register_verify_login_refresh_logout(api, client, container, monkeypatch):
    user = api.register("pijus")
    assert user["emailVerified"] is False and user["displayName"] == "pijus"
    login = client.post("/auth/login", json={"email": "PIJUS@example.com", "password": "password123"})
    assert login.status_code == 403 and login.json()["error"]["code"] == "EMAIL_NOT_VERIFIED"

    verified = client.post("/auth/verify-email", json={"token": api.verification_token("pijus@example.com")})
    assert verified.status_code == 200
    assert "refresh_token" in verified.cookies
    again = client.post("/auth/verify-email", json={"token": api.verification_token("pijus@example.com")})
    assert again.json()["error"]["code"] == "INVALID_VERIFICATION_TOKEN"

    login = client.post("/auth/login", json={"email": "pijus@example.com", "password": "password123"})
    assert login.status_code == 200
    tokens = login.json()
    assert tokens["user"]["tag"] == "pijus" and tokens["accessTokenExpiresAt"].endswith("Z")

    headers = {"Authorization": f"Bearer {tokens['accessToken']}"}
    assert client.get("/users/me", headers=headers).json()["email"] == "pijus@example.com"

    rotated = client.post("/auth/refresh", json={"refreshToken": tokens["refreshToken"]})
    assert rotated.status_code == 200
    # Reuse after the grace window for concurrent tabs is treated as theft (see test_session_security.py).
    later = container.clock.now() + timedelta(minutes=1)
    monkeypatch.setattr(container.clock, "now", lambda: later)
    reused = client.post("/auth/refresh", json={"refreshToken": tokens["refreshToken"]})
    assert reused.json()["error"]["code"] == "INVALID_REFRESH_TOKEN"
    revoked = client.post("/auth/refresh", json={"refreshToken": rotated.json()["refreshToken"]})
    assert revoked.status_code == 401

    assert client.post("/auth/logout", json={}, headers=headers).status_code == 204


def test_refresh_from_cookie(api, client):
    api.user("rokas")
    response = client.post("/auth/refresh", json={})
    assert response.status_code == 200


def test_register_conflicts_and_validation(api, client):
    api.register("rokas")
    taken = client.post("/auth/register", json={"email": "ROKAS@example.com", "tag": "other", "password": "password123"})
    assert taken.json()["error"]["code"] == "EMAIL_TAKEN"
    tag = client.post("/auth/register", json={"email": "x@example.com", "tag": "Rokas", "password": "password123"})
    assert tag.json()["error"]["code"] == "TAG_TAKEN"
    bad = client.post("/auth/register", json={"email": "nope", "tag": "admin", "password": "short"})
    assert bad.status_code == 400
    assert bad.json()["error"]["code"] == "VALIDATION_ERROR"
    reserved = client.post("/auth/register", json={"email": "y@example.com", "tag": "admin", "password": "password123"})
    assert reserved.json()["error"]["details"][0]["field"] == "tag"
    assert client.get("/users/tag-available", params={"tag": "rokas"}).json() == {"available": False}
    assert client.get("/users/tag-available", params={"tag": "free_tag"}).json() == {"available": True}


def test_failed_logins_are_rate_limited(api, client):
    api.user("arturas")
    for _ in range(10):
        assert client.post("/auth/login", json={"email": "arturas@example.com", "password": "wrong-pass"}).status_code == 401
    blocked = client.post("/auth/login", json={"email": "arturas@example.com", "password": "password123"})
    assert blocked.status_code == 429 and int(blocked.headers["Retry-After"]) > 0


def test_resend_verification_invalidates_old_links(api, client):
    api.register("ema")
    first = api.verification_token("ema@example.com")
    assert client.post("/auth/resend-verification", json={"email": "ema@example.com"}).status_code == 204
    assert client.post("/auth/verify-email", json={"token": first}).status_code == 400
    second = api.verification_token("ema@example.com")
    assert client.post("/auth/verify-email", json={"token": second}).status_code == 200
    for _ in range(3):
        client.post("/auth/resend-verification", json={"email": "nobody@example.com"})
    assert client.post("/auth/resend-verification", json={"email": "nobody@example.com"}).status_code == 429


def test_profile_and_preferences(api):
    user = api.user("lina")
    updated = api.call("PATCH", "/users/me", user, json={"displayName": "  Lina 🚀 ", "availability": "BUSY"}).json()
    assert updated["displayName"] == "Lina 🚀" and updated["availability"] == "BUSY"
    prefs = api.call("PATCH", "/users/me/preferences", user, json={"dateFormat": "DMY", "timeZone": "Europe/Vilnius"})
    assert prefs.json()["timeZone"] == "Europe/Vilnius"
    bad = api.call("PATCH", "/users/me/preferences", user, json={"timeZone": "Mars/Base"})
    assert bad.status_code == 400


def test_missing_and_bad_tokens(client):
    assert client.get("/users/me").json()["error"]["code"] == "UNAUTHORIZED"
    assert client.get("/users/me", headers={"Authorization": "Bearer nope"}).status_code == 401
