import asyncio
import json
import logging
from collections.abc import Awaitable, Callable, Iterable
from typing import Any

from django.db import transaction

from ...contracts.serialize import to_jsonable

logger = logging.getLogger("teamspace.realtime")
CHANNEL = "teamspace.events"
Handler = Callable[[dict[str, Any]], Awaitable[None]]


class MemoryBroker:
    def __init__(self) -> None:
        self._loop: asyncio.AbstractEventLoop | None = None
        self._queue: asyncio.Queue[dict[str, Any]] | None = None

    def publish(self, envelope: dict[str, Any]) -> None:
        if self._loop is not None and self._queue is not None:
            self._loop.call_soon_threadsafe(self._queue.put_nowait, envelope)

    async def run(self, handler: Handler) -> None:
        self._loop, self._queue = asyncio.get_running_loop(), asyncio.Queue()
        while True:
            await handler(await self._queue.get())


class RedisBroker:
    def __init__(self, url: str) -> None:
        import redis
        import redis.asyncio as aioredis

        self._sync = redis.Redis.from_url(url)
        self._async = aioredis.Redis.from_url(url)

    def publish(self, envelope: dict[str, Any]) -> None:
        self._sync.publish(CHANNEL, json.dumps(envelope))

    async def run(self, handler: Handler) -> None:
        async with self._async.pubsub() as pubsub:
            await pubsub.subscribe(CHANNEL)
            async for item in pubsub.listen():
                if item["type"] == "message":
                    await handler(json.loads(item["data"]))


class AfterCommitPublisher:
    def __init__(self, broker: MemoryBroker | RedisBroker) -> None:
        self._broker = broker

    def event(self, group: str, name: str, data: dict[str, Any], exclude_user: int | None = None) -> None:
        self._send({"kind": "event", "group": group, "event": name, "data": to_jsonable(data),
                    "excludeUser": exclude_user})

    def join(self, user_id: int, groups: Iterable[str]) -> None:
        self._send({"kind": "join", "userId": user_id, "groups": list(groups)})

    def leave(self, user_id: int, groups: Iterable[str]) -> None:
        self._send({"kind": "leave", "userId": user_id, "groups": list(groups)})

    def drop(self, group: str) -> None:
        self._send({"kind": "drop", "group": group})

    def revoke_sessions(self, user_id: int, session_id: str | None) -> None:
        self._send({"kind": "revoke", "userId": user_id, "sessionId": session_id})

    def _send(self, envelope: dict[str, Any]) -> None:
        transaction.on_commit(lambda: self._safe_publish(envelope))

    def _safe_publish(self, envelope: dict[str, Any]) -> None:
        try:
            self._broker.publish(envelope)
        except Exception:
            logger.exception("Publishing a realtime event failed")
