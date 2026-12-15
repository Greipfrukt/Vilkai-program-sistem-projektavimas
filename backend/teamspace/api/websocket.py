import asyncio
import json
import time

from asgiref.sync import sync_to_async
from django.db import close_old_connections
from fastapi import APIRouter, WebSocket, WebSocketDisconnect
from fastapi.responses import JSONResponse
from starlette.websockets import WebSocketState

from ..container import Container
from ..contracts.serialize import to_jsonable
from ..domain import errors
from ..domain.groups import channel_group
from ..infrastructure.realtime.hub import TOKEN_REVOKED, Connection, frame
from .errors import error_body

api = APIRouter()
MAX_FRAME = 4096
TYPING_THROTTLE = 2
OFFLINE_GRACE = 5.0
TOKEN_EXPIRED = TOKEN_REVOKED
# Browsers do not expose WebSocket ping frames to the page, so the server also sends this event: the client
# treats 30 s without any frame as a lost connection (spec 7.1, Heartbeat). Clients ignore unknown events.
HEARTBEAT_INTERVAL = 15.0
ACTIONS = {"typing.start": ("typing.started", True), "typing.stop": ("typing.stopped", False)}


def _db(fn):
    def call(*args, **kwargs):
        close_old_connections()
        try:
            return fn(*args, **kwargs)
        finally:
            close_old_connections()

    return sync_to_async(call, thread_sensitive=False)


class RealtimeSession:
    def __init__(self, container: Container, connection: Connection) -> None:
        self._c = container
        self._connection = connection

    async def handle(self, raw: str) -> None:
        try:
            payload = json.loads(raw)
            action = payload["action"]
            channel_id = payload["data"]["channelId"]
            if action not in ACTIONS or not isinstance(channel_id, int) or isinstance(channel_id, bool) or channel_id < 1:
                raise ValueError
        except (ValueError, KeyError, TypeError):
            await self._error("VALIDATION_ERROR", "Frame is not valid.", None)
            return
        try:
            user = await _db(self._c.realtime.typing_user)(self._connection.user_id, channel_id)
        except errors.DomainError:
            # Spec 7.2: a channel the user cannot view (also one of a team they are not in) is CHANNEL_NOT_FOUND.
            await self._error("CHANNEL_NOT_FOUND", "Channel not found.", action)
            return
        event, starting = ACTIONS[action]
        if starting:
            # Throttled per user and channel, so several tabs or a typing.stop in between do not bypass it.
            key = f"typing:{user.id}:{channel_id}"
            if self._c.limiter.retry_after(key, 1, TYPING_THROTTLE) is not None:
                return
            self._c.limiter.hit(key, TYPING_THROTTLE)
            data = {"channelId": channel_id, "user": to_jsonable(user)}
        else:
            data = {"channelId": channel_id, "userId": user.id}
        envelope = {"kind": "event", "group": channel_group(channel_id), "event": event, "data": data,
                    "excludeUser": user.id}
        await asyncio.to_thread(self._c.broker.publish, envelope)

    async def _error(self, code: str, message: str, action: str | None) -> None:
        await self._connection.send(frame("connection.error", {"code": code, "message": message, "action": action}))


async def _heartbeat(connection: Connection) -> None:
    while True:
        await asyncio.sleep(HEARTBEAT_INTERVAL)
        await connection.send(frame("connection.heartbeat", {}))


async def _go_offline_later(container: Container, user_id: int, grace: object) -> None:
    await asyncio.sleep(OFFLINE_GRACE)
    if container.hub.end_grace(user_id, grace):
        await _db(container.presence.publish_status)(user_id)


@api.websocket("/api/v1/ws")
async def realtime(websocket: WebSocket) -> None:
    container: Container = websocket.app.state.container
    header = websocket.headers.get("authorization", "").removeprefix("Bearer ")
    token = websocket.query_params.get("access_token") or header
    try:
        user = await _db(container.auth.authenticate)(token)
        claims = container.auth.claims(token)
    except errors.DomainError as exc:
        await websocket.send_denial_response(JSONResponse(error_body(exc.code, exc.message), status_code=401))
        return
    await websocket.accept()
    connection = Connection(websocket, user.id, claims.get("sid") or None)
    first = container.hub.register(connection)
    try:
        container.hub.attach(connection, await _db(container.realtime.connect)(user.id))
    except BaseException:
        grace = container.hub.unregister(connection)
        if grace is not None:
            asyncio.ensure_future(_go_offline_later(container, user.id, grace))
        raise
    await connection.send(frame("connection.ready", {"connectionId": connection.id, "userId": user.id}))
    if first:
        await _db(container.presence.publish_status)(user.id)
    session = RealtimeSession(container, connection)
    expiry = asyncio.get_running_loop().call_later(
        max(0.0, claims["exp"] - time.time()), lambda: asyncio.ensure_future(websocket.close(code=TOKEN_EXPIRED)))
    heartbeat = asyncio.ensure_future(_heartbeat(connection))
    try:
        while websocket.application_state is WebSocketState.CONNECTED:
            raw = await websocket.receive_text()
            if len(raw.encode()) > MAX_FRAME:
                await websocket.close(code=1009)
                break
            await session.handle(raw)
    except WebSocketDisconnect:
        pass
    finally:
        expiry.cancel()
        heartbeat.cancel()
        grace = container.hub.unregister(connection)
        if grace is not None:
            asyncio.ensure_future(_go_offline_later(container, user.id, grace))
