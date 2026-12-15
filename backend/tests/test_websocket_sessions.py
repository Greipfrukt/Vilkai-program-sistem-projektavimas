from datetime import timedelta

import pytest
from starlette.websockets import WebSocketDisconnect

from teamspace.api import websocket as ws_module
from teamspace.services.auth import REFRESH_REUSE_GRACE


def receive_until(ws, event_name, limit=20):
    for _ in range(limit):
        event = ws.receive_json()
        if event["event"] == event_name:
            return event
    raise AssertionError(f"{event_name} not received")


def second_session(client) -> dict:
    data = client.post("/auth/login", json={"email": "pijus@example.com", "password": "password123"}).json()
    return {"token": data["accessToken"], "refresh": data["refreshToken"]}


def connect(client, token):
    ws = client.websocket_connect(f"/api/v1/ws?access_token={token}")
    return ws


def assert_closed_with(ws, code):
    with pytest.raises(WebSocketDisconnect) as closed:
        for _ in range(20):
            ws.receive_json()
    assert closed.value.code == code


def test_logout_closes_only_that_sessions_websockets_with_4401(api, client):
    """Spec 7.1: 4401 = token expired or revoked. Logging out revokes one session, not the user's others."""
    user = api.user("pijus")
    other = second_session(client)
    token = user["headers"]["Authorization"].split()[1]
    with connect(client, token) as ws, connect(client, other["token"]) as other_ws:
        assert ws.receive_json()["event"] == "connection.ready"
        assert other_ws.receive_json()["event"] == "connection.ready"
        logout = client.post("/auth/logout", headers=user["headers"], json={"refreshToken": user["refresh"]})
        assert logout.status_code == 204
        assert_closed_with(ws, 4401)
        other_ws.send_text("not json")
        assert receive_until(other_ws, "connection.error")["data"]["code"] == "VALIDATION_ERROR"


def test_session_survives_refresh_and_is_still_revocable(api, client):
    """The session id is kept when the refresh token rotates, so logging out with the new token still closes it."""
    user = api.user("pijus")
    rotated = client.post("/auth/refresh", json={"refreshToken": user["refresh"]}).json()
    headers = {"Authorization": f"Bearer {rotated['accessToken']}"}
    with connect(client, rotated["accessToken"]) as ws:
        assert ws.receive_json()["event"] == "connection.ready"
        client.post("/auth/logout", headers=headers, json={"refreshToken": rotated["refreshToken"]})
        assert_closed_with(ws, 4401)


def test_refresh_token_theft_closes_every_session_with_4401(api, client, container, monkeypatch):
    user = api.user("pijus")
    other = second_session(client)
    client.post("/auth/refresh", json={"refreshToken": user["refresh"]})
    token = user["headers"]["Authorization"].split()[1]
    with connect(client, token) as ws, connect(client, other["token"]) as other_ws:
        assert ws.receive_json()["event"] == "connection.ready"
        assert other_ws.receive_json()["event"] == "connection.ready"
        later = container.clock.now() + REFRESH_REUSE_GRACE + timedelta(seconds=1)
        monkeypatch.setattr(container.clock, "now", lambda: later)
        assert client.post("/auth/refresh", json={"refreshToken": user["refresh"]}).status_code == 401
        assert_closed_with(ws, 4401)
        assert_closed_with(other_ws, 4401)


def test_server_sends_heartbeat_events_so_browsers_can_detect_silence(api, client, monkeypatch):
    """Browsers cannot see ping frames; the client's 30 s rule (spec 7.1) relies on this event."""
    monkeypatch.setattr(ws_module, "HEARTBEAT_INTERVAL", 0.05)
    user = api.user("pijus")
    with connect(client, user["headers"]["Authorization"].split()[1]) as ws:
        assert ws.receive_json()["event"] == "connection.ready"
        heartbeat = receive_until(ws, "connection.heartbeat")
        assert heartbeat["data"] == {} and heartbeat["occurredAt"].endswith("Z")


def test_presence_grace_keeps_a_reconnecting_user_online_without_duplicate_events():
    """Spec 7.3: OFFLINE only 5 s after the last connection closes; a quick reconnect is not a new ONLINE."""
    from teamspace.infrastructure.realtime.hub import Connection, ConnectionHub

    hub = ConnectionHub()
    first = Connection(object(), user_id=7)
    assert hub.register(first) is True
    grace = hub.unregister(first)
    assert grace is not None and hub.online_ids([7]) == {7}
    again = Connection(object(), user_id=7)
    assert hub.register(again) is False
    assert hub.end_grace(7, grace) is False and hub.online_ids([7]) == {7}
    later = hub.unregister(again)
    assert hub.end_grace(7, grace) is False
    assert hub.end_grace(7, later) is True and hub.online_ids([7]) == set()


def test_typing_in_a_team_the_user_is_not_in_is_channel_not_found(api, client):
    owner, outsider = api.user("pijus"), api.user("rokas")
    team = api.team(owner)
    with connect(client, outsider["headers"]["Authorization"].split()[1]) as ws:
        assert ws.receive_json()["event"] == "connection.ready"
        ws.send_json({"action": "typing.start", "data": {"channelId": team["generalChannelId"]}})
        assert receive_until(ws, "connection.error")["data"]["code"] == "CHANNEL_NOT_FOUND"
