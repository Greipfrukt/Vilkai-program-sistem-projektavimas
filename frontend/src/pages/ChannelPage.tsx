import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useEffect, useMemo, useRef, useState, type KeyboardEvent } from "react";
import { useSearchParams } from "react-router-dom";
import { ApiError, api, errorMessage, unwrap, type Message, type UserRef } from "../api/client";
import MessageItem from "../components/MessageItem";
import { errorKind, ErrorPage, Modal } from "../components/ui";
import { useMe } from "../hooks/auth";
import { keys, useChannels, useMessages, usePins, useUnread, type MessagePages } from "../hooks/queries";
import { useNumberParam, useTeamContext } from "../hooks/team";
import { formatDateTime } from "../lib/format";
import { realtime } from "../realtime/connection";
import { useTyping } from "../realtime/typing";

const TYPING_INTERVAL = 3000;
const HIGHLIGHT_MS = 2000;

function PinnedList({ channelId, onOpen, onClose }: { channelId: number; onOpen: (id: number) => void; onClose: () => void }) {
  const me = useMe();
  const { data } = usePins(channelId);
  return (
    <Modal title={`Pinned (${data?.pinnedCount ?? 0})`} onClose={onClose}>
      <ul className="max-h-96 divide-y divide-slate-100 overflow-y-auto">
        {(data?.items ?? []).map((pin) => (
          <li key={pin.message?.id}>
            <button className="w-full py-2 text-left text-sm hover:bg-slate-50" onClick={() => onOpen(pin.message!.id!)}>
              <div className="font-medium">{pin.message?.author?.displayName ?? "System"}</div>
              <div className="text-slate-600">{pin.message?.preview}</div>
              <div className="text-xs text-slate-400">
                Pinned by {pin.pinnedBy?.displayName} · {formatDateTime(pin.pinnedAt!, me)}
              </div>
            </button>
          </li>
        ))}
      </ul>
    </Modal>
  );
}

function Composer({ channelId, replyTo, onCancelReply }: { channelId: number; replyTo: Message | null; onCancelReply: () => void }) {
  const client = useQueryClient();
  const [text, setText] = useState("");
  const [error, setError] = useState<string | null>(null);
  const lastTyping = useRef(0);
  const pending = useRef<{ key: string; clientMessageId: string } | null>(null);
  const failedReply = useRef<{ content: string; parentId: number } | null>(null);
  const input = useRef<HTMLTextAreaElement>(null);
  const mentionQuery = /(?:^|\s)@([A-Za-z0-9_.]{3,32})$/.exec(text)?.[1] ?? "";
  const { data: suggestions } = useQuery({
    queryKey: ["mention-suggestions", channelId, mentionQuery],
    enabled: mentionQuery.length >= 3,
    queryFn: () => unwrap(api.GET("/channels/{channelId}/mention-suggestions", { params: { path: { channelId }, query: { q: mentionQuery } } })),
  });

  useEffect(() => {
    input.current?.focus();
  }, [replyTo, channelId]);

  useEffect(() => () => realtime.send("typing.stop", { channelId }), [channelId]);

  const change = (value: string) => {
    setText(value);
    if (value.trim() && Date.now() - lastTyping.current > TYPING_INTERVAL) {
      lastTyping.current = Date.now();
      realtime.send("typing.start", { channelId });
    }
    if (!value.trim() && lastTyping.current) {
      lastTyping.current = 0;
      realtime.send("typing.stop", { channelId });
    }
  };

  const pickMention = (user: UserRef | "channel") => {
    const tag = user === "channel" ? "channel" : user.tag;
    setText(text.replace(/@([A-Za-z0-9_.]*)$/, `@${tag} `));
    input.current?.focus();
  };

  const deliver = async (content: string, parentId: number | null, clientMessageId: string, attempt = 0): Promise<void> => {
    try {
      const message = await unwrap(
        api.POST("/channels/{channelId}/messages", { params: { path: { channelId } }, body: { content, clientMessageId, parentId } }),
      );
      client.setQueriesData<MessagePages>({ queryKey: ["messages", channelId] }, (data) => {
        if (!data || data.pages.some((p) => p.items.some((m) => m.id === message.id))) return data;
        const last = data.pages[data.pages.length - 1];
        if (last.nextCursor) return data;
        return { ...data, pages: [...data.pages.slice(0, -1), { ...last, items: [...last.items, message] }] };
      });
      if (pending.current?.clientMessageId === clientMessageId) pending.current = null;
      setError(null);
    } catch (err) {
      if (err instanceof ApiError && err.status === 429 && attempt < 3) {
        setError("Sending too fast, retrying…");
        await new Promise((resolve) => setTimeout(resolve, (err.retryAfter ?? 2) * 1000));
        return deliver(content, parentId, clientMessageId, attempt + 1);
      }
      // Give the text back so nothing is lost; sending it again reuses the same clientMessageId, so a
      // request that did reach the server is not duplicated (spec 2.6).
      setText((current) => (current.trim() ? current : content));
      failedReply.current = parentId ? { content, parentId } : null;
      setError(`${errorMessage(err)} Your message was not sent; press Enter to try again.`);
    }
  };

  const send = (): void => {
    const content = text.trim();
    if (!content) return;
    const retried = failedReply.current?.content === content ? failedReply.current.parentId : null;
    const parentId = replyTo?.id ?? retried;
    failedReply.current = null;
    const key = JSON.stringify([channelId, parentId, content]);
    if (pending.current?.key !== key) pending.current = { key, clientMessageId: crypto.randomUUID() };
    const { clientMessageId } = pending.current;
    // Clear at once: the user may keep typing the next message while this one is on its way.
    setText("");
    setError(null);
    // No typing.stop on send (spec 7.3): receivers clear the indicator on message.created from this author.
    onCancelReply();
    void deliver(content, parentId, clientMessageId);
  };

  const keyDown = (event: KeyboardEvent<HTMLTextAreaElement>) => {
    if (event.key === "Enter" && !event.shiftKey) {
      event.preventDefault();
      send();
    }
  };

  const options = suggestions?.items ?? [];
  return (
    <div className="relative border-t border-slate-200 bg-white p-3">
      {mentionQuery.length >= 3 && (options.length > 0 || suggestions?.canMentionChannel) && (
        <ul className="absolute bottom-full left-3 mb-1 w-64 rounded-md border border-slate-200 bg-white shadow-lg">
          {suggestions?.canMentionChannel && "channel".startsWith(mentionQuery.toLowerCase()) && (
            <li>
              <button className="w-full px-3 py-1 text-left text-sm hover:bg-slate-50" onClick={() => pickMention("channel")}>
                @channel <span className="text-slate-400">notify everyone</span>
              </button>
            </li>
          )}
          {options.map((user) => (
            <li key={user.id}>
              <button className="w-full px-3 py-1 text-left text-sm hover:bg-slate-50" onClick={() => pickMention(user)}>
                {user.displayName} <span className="text-slate-400">@{user.tag}</span>
              </button>
            </li>
          ))}
        </ul>
      )}
      {replyTo && (
        <div className="mb-2 flex items-center justify-between rounded bg-slate-100 px-2 py-1 text-xs text-slate-600">
          <span className="truncate">
            Replying to {replyTo.author ? `${replyTo.author.displayName}: ` : ""}
            {replyTo.content}
          </span>
          <button onClick={onCancelReply}>✕</button>
        </div>
      )}
      <div className="flex gap-2">
        <textarea
          ref={input}
          className="input resize-none"
          rows={2}
          placeholder="Write a message. Enter sends, Shift+Enter adds a line."
          value={text}
          maxLength={4000}
          onChange={(e) => change(e.target.value)}
          onKeyDown={keyDown}
        />
        <button className="btn-primary" onClick={send} disabled={!text.trim()}>
          Send
        </button>
      </div>
      {error && <p className="mt-1 text-xs text-red-600">{error}</p>}
    </div>
  );
}

export default function ChannelPage() {
  const channelId = useNumberParam("channelId");
  const { team, isManager } = useTeamContext();
  const teamId = team.id!;
  const me = useMe();
  const client = useQueryClient();
  const [params, setParams] = useSearchParams();
  const aroundParam = params.get("around") ? Number(params.get("around")) : undefined;
  const { data: channels = [] } = useChannels(teamId);
  const { data: unread = [], isFetched, isFetching } = useUnread(teamId);
  // Cached counts can predate messages that arrived while another page was open; wait for the refetch.
  const unreadLoaded = isFetched && !isFetching;
  const channel = channels.find((c) => c.id === channelId);

  const [divider, setDivider] = useState<{ channelId: number; messageId: number | null } | null>(null);
  useEffect(() => {
    if (!unreadLoaded || divider?.channelId === channelId) return;
    const state = unread.find((u) => u.channelId === channelId);
    setDivider({ channelId, messageId: state?.unreadCount ? state.firstUnreadMessageId ?? null : null });
  }, [unreadLoaded, unread, channelId, divider]);

  const dividerId = divider?.channelId === channelId ? divider.messageId : null;
  const around = aroundParam ?? dividerId ?? undefined;
  const messages = useMessages(channelId, around);
  const items = useMemo(() => messages.data?.pages.flatMap((page) => page.items) ?? [], [messages.data]);
  const { data: pins } = usePins(channelId);
  const typing = useTyping(channelId);
  const [replyTo, setReplyTo] = useState<Message | null>(null);
  const [showPins, setShowPins] = useState(false);
  const [highlight, setHighlight] = useState<number | null>(null);
  const bottom = useRef<HTMLDivElement>(null);
  const scroller = useRef<HTMLDivElement>(null);
  const atBottom = useRef(false);
  const shownNewest = useRef<{ channelId: number; id: number } | null>(null);
  const lastRead = useRef(0);
  const nearBottom = () => {
    const el = scroller.current;
    return !!el && el.scrollHeight - el.scrollTop - el.clientHeight < 80;
  };

  useEffect(() => {
    if (!aroundParam) return;
    setHighlight(aroundParam);
    const timer = window.setTimeout(() => setHighlight(null), HIGHLIGHT_MS);
    return () => window.clearTimeout(timer);
  }, [aroundParam]);

  useEffect(() => {
    const target = around ? document.getElementById(`message-${around}`) : null;
    if (target) target.scrollIntoView({ block: "center" });
    else bottom.current?.scrollIntoView();
    atBottom.current = nearBottom();
  }, [around, messages.isSuccess, channelId]);

  const newest = items[items.length - 1];
  useEffect(() => {
    if (!newest || messages.hasNextPage) {
      shownNewest.current = null;
      return;
    }
    const previous = shownNewest.current;
    shownNewest.current = { channelId, id: newest.id! };
    const arrived = previous?.channelId === channelId && previous.id !== newest.id;
    if (arrived && (atBottom.current || newest.author?.id === me.id)) {
      atBottom.current = true;
      bottom.current?.scrollIntoView({ behavior: "smooth" });
    }
  }, [newest, messages.hasNextPage, channelId, me.id]);

  useEffect(() => {
    const target = newest && !messages.hasNextPage ? document.getElementById(`message-${newest.id}`) : null;
    if (!newest || !target) return;
    let visible = false;
    const markRead = () => {
      if (!visible || !document.hasFocus() || lastRead.current >= newest.id!) return;
      lastRead.current = newest.id!;
      api
        .PATCH("/channels/{channelId}/read-state", { params: { path: { channelId } }, body: { lastReadMessageId: newest.id! } })
        .then(() => client.invalidateQueries({ queryKey: keys.unread(teamId) }));
    };
    const observer = new IntersectionObserver(
      ([entry]) => {
        visible = entry.isIntersecting;
        markRead();
      },
      { root: scroller.current },
    );
    observer.observe(target);
    window.addEventListener("focus", markRead);
    return () => {
      observer.disconnect();
      window.removeEventListener("focus", markRead);
    };
  }, [newest, messages.hasNextPage, channelId, teamId, client]);

  useEffect(() => {
    lastRead.current = 0;
    setReplyTo(null);
  }, [channelId]);

  const openOriginal = (messageId: number) => {
    setShowPins(false);
    setParams({ around: String(messageId) });
  };

  const leave = async () => {
    await api.POST("/channels/{channelId}/leave", { params: { path: { channelId } } });
    client.invalidateQueries({ queryKey: keys.channels(teamId) });
  };

  if (messages.error) {
    return errorKind(messages.error) === "no-access"
      ? <ErrorPage kind="no-access" title="Channel not found" />
      : <ErrorPage kind="server" onRetry={() => void messages.refetch()} />;
  }
  const latestPin = pins?.items?.[0];

  return (
    <div className="flex h-full flex-col">
      <div className="flex items-center gap-3 border-b border-slate-200 bg-white px-4 py-2">
        <h1 className="font-semibold">
          {channel?.type === "PRIVATE" ? "🔒 " : "# "}
          {channel?.name}
        </h1>
        <button className="btn-ghost text-xs" onClick={() => setShowPins(true)}>
          📌 Pinned ({pins?.pinnedCount ?? 0})
        </button>
        {channel?.type === "PRIVATE" && (
          <button className="btn-ghost ml-auto text-xs" onClick={leave}>
            Leave channel
          </button>
        )}
      </div>
      {latestPin && (
        <button className="truncate border-b border-amber-200 bg-amber-50 px-4 py-1 text-left text-sm text-amber-900" onClick={() => setShowPins(true)}>
          📌 {latestPin.message?.author?.displayName ?? "System"}: {latestPin.message?.preview}
        </button>
      )}
      <div ref={scroller} className="min-h-0 flex-1 overflow-y-auto py-2" onScroll={() => (atBottom.current = nearBottom())}>
        {messages.hasPreviousPage && (
          <div className="text-center">
            <button className="btn-ghost text-xs" onClick={() => messages.fetchPreviousPage()} disabled={messages.isFetchingPreviousPage}>
              Load older messages
            </button>
          </div>
        )}
        {messages.isLoading && <p className="px-4 text-slate-500">Loading…</p>}
        {items.map((message) => (
          <div key={message.id}>
            {message.id === dividerId && (
              <div className="my-1 flex items-center gap-2 px-4 text-xs font-semibold text-red-600">
                <span className="h-px flex-1 bg-red-300" />
                NEW
                <span className="h-px flex-1 bg-red-300" />
              </div>
            )}
            <MessageItem
              message={message}
              me={me}
              isManager={isManager}
              highlighted={highlight === message.id}
              onReply={setReplyTo}
              onOpenOriginal={openOriginal}
            />
          </div>
        ))}
        {messages.hasNextPage && (
          <div className="text-center">
            <button className="btn-ghost text-xs" onClick={() => messages.fetchNextPage()} disabled={messages.isFetchingNextPage}>
              Load newer messages
            </button>
            <button className="btn-ghost text-xs" onClick={() => { setParams({}); setDivider({ channelId, messageId: null }); }}>
              Jump to latest
            </button>
          </div>
        )}
        <div ref={bottom} />
      </div>
      <div className="h-5 px-4 text-xs text-slate-500">
        {typing.length > 0 && `${typing.map((t) => t.displayName).join(", ")} ${typing.length > 1 ? "are" : "is"} typing…`}
      </div>
      <Composer channelId={channelId} replyTo={replyTo} onCancelReply={() => setReplyTo(null)} />
      {showPins && <PinnedList channelId={channelId} onOpen={openOriginal} onClose={() => setShowPins(false)} />}
    </div>
  );
}
