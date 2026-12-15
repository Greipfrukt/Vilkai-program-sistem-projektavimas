import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { api, errorMessage, unwrap, type Me, type Message, type ReactionSummary } from "../api/client";
import { keys, type MessagePages } from "../hooks/queries";
import { formatDateTime } from "../lib/format";
import Highlighted from "./Highlighted";
import { Avatar } from "./ui";

const QUICK_EMOJI = ["👍", "❤️", "😂", "🎉", "😮", "👀"];

type Props = {
  message: Message;
  me: Me;
  isManager: boolean;
  highlighted: boolean;
  onReply: (message: Message) => void;
  onOpenOriginal: (messageId: number) => void;
};

function replaceInCache(pages: MessagePages | undefined, message: Message): MessagePages | undefined {
  if (!pages) return pages;
  return { ...pages, pages: pages.pages.map((p) => ({ ...p, items: p.items.map((m) => (m.id === message.id ? message : m)) })) };
}

function ReactionChip({ messageId, reaction, onToggle }: { messageId: number; reaction: ReactionSummary; onToggle: () => void }) {
  const [hovered, setHovered] = useState(false);
  const [requested, setRequested] = useState(false);
  const emoji = reaction.emoji!;
  const { data } = useQuery({
    queryKey: ["reaction-users", messageId, emoji, reaction.count],
    enabled: requested,
    queryFn: () => unwrap(api.GET("/messages/{messageId}/reactions/{emoji}/users", { params: { path: { messageId, emoji } } })),
  });
  const users = data?.items ?? [];
  const more = (reaction.count ?? 0) - users.length;
  return (
    <span className="relative" onMouseEnter={() => { setHovered(true); setRequested(true); }} onMouseLeave={() => setHovered(false)}>
      <button
        className={`rounded-full border px-2 text-sm ${reaction.reactedByMe ? "border-indigo-400 bg-indigo-50" : "border-slate-200 bg-white"}`}
        onClick={onToggle}
      >
        {emoji} {reaction.count}
      </button>
      {hovered && (
        <span className="absolute bottom-full left-0 z-20 mb-1 whitespace-nowrap rounded bg-slate-800 px-2 py-0.5 text-xs text-white">
          {data ? `${users.map((u) => u.displayName).join(", ")}${more > 0 ? ` and ${more} more` : ""}` : "Loading…"}
        </span>
      )}
    </span>
  );
}

export default function MessageItem({ message, me, isManager, highlighted, onReply, onOpenOriginal }: Props) {
  const client = useQueryClient();
  const [editing, setEditing] = useState(false);
  const [draft, setDraft] = useState(message.content ?? "");
  const [picker, setPicker] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const messageId = message.id!;
  const channelId = message.channelId!;
  const isSystem = message.type === "SYSTEM";
  const isMine = message.author?.id === me.id;

  const store = (updated: Message) => client.setQueriesData<MessagePages>({ queryKey: ["messages", channelId] }, (d) => replaceInCache(d, updated));
  const fail = (err: unknown) => setError(errorMessage(err));

  const edit = useMutation({
    mutationFn: () => unwrap(api.PATCH("/messages/{messageId}", { params: { path: { messageId } }, body: { content: draft } })),
    onSuccess: (updated) => {
      store(updated);
      setEditing(false);
      setError(null);
    },
    onError: fail,
  });
  const remove = useMutation({
    mutationFn: () => unwrap(api.DELETE("/messages/{messageId}", { params: { path: { messageId } } })),
    onSuccess: store,
    onError: fail,
  });
  const react = useMutation({
    mutationFn: async ({ emoji, mine }: { emoji: string; mine: boolean }) =>
      mine
        ? unwrap(api.DELETE("/messages/{messageId}/reactions/{emoji}", { params: { path: { messageId, emoji } } }))
        : unwrap(api.POST("/messages/{messageId}/reactions", { params: { path: { messageId } }, body: { emoji } })),
    onSuccess: (result) => store({ ...message, reactions: result.reactions ?? [] }),
    onError: fail,
  });
  const pin = useMutation({
    mutationFn: () =>
      message.isPinned
        ? unwrap(api.DELETE("/channels/{channelId}/pins/{messageId}", { params: { path: { channelId, messageId } } }))
        : unwrap(api.POST("/channels/{channelId}/pins", { params: { path: { channelId } }, body: { messageId } })),
    onSuccess: () => {
      store({ ...message, isPinned: !message.isPinned });
      client.invalidateQueries({ queryKey: keys.pins(channelId) });
    },
    onError: fail,
  });

  if (isSystem) {
    return (
      <div id={`message-${messageId}`} className={`group flex items-center gap-2 px-4 py-1 text-sm text-slate-500 ${highlighted ? "bg-yellow-100" : ""}`}>
        <span className="italic">{message.content}</span>
        <span className="text-xs text-slate-400">{formatDateTime(message.createdAt!, me)}</span>
        <button className="ml-auto hidden text-xs text-indigo-600 group-hover:inline" onClick={() => onReply(message)}>
          Reply
        </button>
      </div>
    );
  }

  const mentionRanges = (message.mentions ?? []).flatMap((m) => {
    const strong = m.type === "CHANNEL" || m.userId === me.id;
    const className = strong ? "bg-amber-200 font-semibold text-amber-900" : "bg-indigo-100 text-indigo-800";
    const text = m.type === "USER" && m.tag ? `@${m.tag}` : undefined;
    return (m.ranges ?? []).map((range) => ({ ...range, text, className }));
  });
  const mentionsMe = (message.mentions ?? []).some((m) => m.type === "CHANNEL" || m.userId === me.id);
  const canDelete = !message.isDeleted && (isMine || isManager);
  const canEdit = !message.isDeleted && isMine && (message.editCount ?? 0) < 5;

  return (
    <div
      id={`message-${messageId}`}
      className={`group relative flex gap-3 px-4 py-2 hover:bg-slate-50 ${highlighted ? "bg-yellow-100" : ""} ${mentionsMe ? "border-l-4 border-amber-400" : ""}`}
    >
      <Avatar name={message.author?.displayName ?? "?"} />
      <div className="min-w-0 flex-1">
        <div className="flex items-baseline gap-2">
          <span className="font-semibold">{message.author?.displayName}</span>
          <span className="text-xs text-slate-400">@{message.author?.tag}</span>
          <span className="text-xs text-slate-400">{formatDateTime(message.createdAt!, me)}</span>
          {message.editedAt && <span className="text-xs text-slate-400">(edited)</span>}
          {message.isPinned && <span className="text-xs text-amber-600">📌 pinned</span>}
        </div>
        {message.parent && (
          <button
            className="mb-1 block max-w-full truncate border-l-2 border-slate-300 pl-2 text-left text-xs text-slate-500 hover:text-slate-700"
            onClick={() => onOpenOriginal(message.parent!.id!)}
          >
            {message.parent.isDeleted
              ? "Message deleted"
              : `${message.parent.author ? `${message.parent.author.displayName}: ` : ""}${message.parent.preview}`}
          </button>
        )}
        {message.isDeleted ? (
          <p className="text-sm italic text-slate-400">Message deleted</p>
        ) : editing ? (
          <div>
            <textarea className="input" value={draft} onChange={(e) => setDraft(e.target.value)} maxLength={4000} rows={3} />
            <div className="mt-1 flex gap-2">
              <button className="btn-primary" disabled={!draft.trim() || draft.trim() === message.content || edit.isPending} onClick={() => edit.mutate()}>
                Save
              </button>
              <button className="btn-secondary" onClick={() => setEditing(false)}>
                Cancel
              </button>
              <span className="self-center text-xs text-slate-400">{5 - (message.editCount ?? 0)} edits left</span>
            </div>
          </div>
        ) : (
          <p className="whitespace-pre-wrap break-words text-sm">
            <Highlighted text={message.content ?? ""} ranges={mentionRanges} />
          </p>
        )}
        {!message.isDeleted && (message.reactions ?? []).length > 0 && (
          <div className="mt-1 flex flex-wrap gap-1">
            {message.reactions!.map((r) => (
              <ReactionChip key={r.emoji} messageId={messageId} reaction={r} onToggle={() => react.mutate({ emoji: r.emoji!, mine: !!r.reactedByMe })} />
            ))}
          </div>
        )}
        {error && <p className="text-xs text-red-600">{error}</p>}
      </div>
      {!message.isDeleted && !editing && (
        <div className="absolute -top-3 right-4 hidden gap-1 rounded-md border border-slate-200 bg-white p-0.5 shadow-sm group-hover:flex">
          <button className="btn-ghost px-2 py-0.5" onClick={() => onReply(message)} title="Reply">
            ↩
          </button>
          <button className="btn-ghost px-2 py-0.5" onClick={() => setPicker(!picker)} title="React">
            🙂
          </button>
          {canEdit && (
            <button className="btn-ghost px-2 py-0.5" onClick={() => { setDraft(message.content ?? ""); setEditing(true); }} title="Edit">
              ✏️
            </button>
          )}
          {isManager && (
            <button className="btn-ghost px-2 py-0.5" onClick={() => pin.mutate()} title={message.isPinned ? "Unpin" : "Pin"}>
              📌
            </button>
          )}
          {canDelete && (
            <button className="btn-ghost px-2 py-0.5" onClick={() => remove.mutate()} title="Delete">
              🗑
            </button>
          )}
        </div>
      )}
      {picker && (
        <div className="absolute right-4 top-5 z-10 flex gap-1 rounded-md border border-slate-200 bg-white p-1 shadow">
          {QUICK_EMOJI.map((emoji) => {
            const mine = !!message.reactions?.find((r) => r.emoji === emoji)?.reactedByMe;
            return (
              <button key={emoji} className="rounded px-1 text-lg hover:bg-slate-100" onClick={() => { react.mutate({ emoji, mine }); setPicker(false); }}>
                {emoji}
              </button>
            );
          })}
        </div>
      )}
    </div>
  );
}
