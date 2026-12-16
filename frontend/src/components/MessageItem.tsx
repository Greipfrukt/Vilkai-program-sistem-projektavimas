import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Pencil, Pin, Reply, SmilePlus, Trash2 } from "lucide-react";
import { useState } from "react";
import { api, errorMessage, unwrap, type Me, type Message, type ReactionSummary } from "../api/client";
import { keys, type MessagePages } from "../hooks/queries";
import { formatDateTime, formatTime } from "../lib/format";
import Highlighted from "./Highlighted";
import { Avatar } from "./ui";

const QUICK_EMOJI = ["👍", "❤️", "😂", "🎉", "😮", "👀"];

type Props = {
  message: Message;
  me: Me;
  isManager: boolean;
  highlighted: boolean;
  /** Follows another message of the same author: no avatar or name, the time shows on hover. */
  compact: boolean;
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
        className={`rounded-full border px-2 text-body ${reaction.reactedByMe ? "border-accent bg-accent-wash" : "border-line bg-surface"}`}
        onClick={onToggle}
      >
        {emoji} {reaction.count}
      </button>
      {hovered && (
        <span className="absolute bottom-full left-0 z-10 mb-1 whitespace-nowrap rounded-control bg-black px-2 py-1 text-caption text-white">
          {data ? `${users.map((u) => u.displayName).join(", ")}${more > 0 ? ` and ${more} more` : ""}` : "Loading…"}
        </span>
      )}
    </span>
  );
}

export default function MessageItem({ message, me, isManager, highlighted, compact, onReply, onOpenOriginal }: Props) {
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
      <div id={`message-${messageId}`} className={`group flex items-baseline gap-2 border-l-4 border-transparent py-1 pl-15 pr-5 text-caption text-muted ${highlighted ? "bg-accent-soft" : ""}`}>
        <span>{message.content}</span>
        <span className="shrink-0 caption" title={formatDateTime(message.createdAt!, me)}>{formatTime(message.createdAt!, me)}</span>
        <button className="link ml-auto hidden text-caption group-hover:inline" onClick={() => onReply(message)}>
          Reply
        </button>
      </div>
    );
  }

  const mentionRanges = (message.mentions ?? []).flatMap((m) => {
    const strong = m.type === "CHANNEL" || m.userId === me.id;
    const className = strong ? "bg-blue-100 font-semibold" : "bg-accent-soft";
    const text = m.type === "USER" && m.tag ? `@${m.tag}` : undefined;
    return (m.ranges ?? []).map((range) => ({ ...range, text, className }));
  });
  const mentionsMe = (message.mentions ?? []).some((m) => m.type === "CHANNEL" || m.userId === me.id);
  const canDelete = !message.isDeleted && (isMine || isManager);
  const canEdit = !message.isDeleted && isMine && (message.editCount ?? 0) < 5;

  return (
    <div
      id={`message-${messageId}`}
      className={`group relative flex gap-3 border-l-4 pl-4 pr-5 ${compact ? "py-0.5" : "pb-0.5 pt-2"} ${highlighted ? "bg-accent-soft" : "hover:bg-hover"} ${mentionsMe ? "border-accent" : "border-transparent"}`}
    >
      {compact ? (
        <span className="w-8 shrink-0 whitespace-nowrap text-center caption leading-5 tracking-tight opacity-0 group-hover:opacity-100" title={formatDateTime(message.createdAt!, me)}>
          {formatTime(message.createdAt!, me).replace(/\s?[AP]M$/i, "")}
        </span>
      ) : (
        <span className="pt-0.5">
          <Avatar id={message.author?.id} name={message.author?.displayName ?? "?"} />
        </span>
      )}
      <div className="min-w-0 flex-1">
        {!compact && (
          <div className="flex flex-wrap items-baseline gap-x-2">
            <span className="font-semibold">{message.author?.displayName}</span>
            <span className="caption" title={formatDateTime(message.createdAt!, me)}>{formatTime(message.createdAt!, me)}</span>
            {message.isPinned && <span className="inline-flex items-center gap-1 text-caption text-accent"><Pin size={12} /> Pinned</span>}
            <span className="caption opacity-0 group-hover:opacity-100">@{message.author?.tag}</span>
          </div>
        )}
        {message.parent && (
          <button
            className="mb-1 block max-w-full truncate border-l-2 border-line-strong pl-2 text-left text-caption text-muted hover:text-ink"
            onClick={() => onOpenOriginal(message.parent!.id!)}
          >
            {message.parent.isDeleted
              ? "Message deleted"
              : `${message.parent.author ? `${message.parent.author.displayName}: ` : ""}${message.parent.preview}`}
          </button>
        )}
        {message.isDeleted ? (
          <p className="text-body italic text-muted">Message deleted</p>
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
              <span className="self-center caption">{5 - (message.editCount ?? 0)} edits left</span>
            </div>
          </div>
        ) : (
          <p className="whitespace-pre-wrap break-words text-body">
            <Highlighted text={message.content ?? ""} ranges={mentionRanges} />
            {message.editedAt && <span className="caption"> (edited)</span>}
          </p>
        )}
        {!message.isDeleted && (message.reactions ?? []).length > 0 && (
          <div className="mt-1 flex flex-wrap gap-1">
            {message.reactions!.map((r) => (
              <ReactionChip key={r.emoji} messageId={messageId} reaction={r} onToggle={() => react.mutate({ emoji: r.emoji!, mine: !!r.reactedByMe })} />
            ))}
          </div>
        )}
        {error && <p className="error-text mt-1">{error}</p>}
      </div>
      {!message.isDeleted && !editing && (
        <div className="absolute popover -top-3 right-4 hidden gap-1 p-1 group-hover:flex">
          <button className="btn-ghost btn-icon" onClick={() => onReply(message)} title="Reply">
            <Reply size={16} />
          </button>
          <button className="btn-ghost btn-icon" onClick={() => setPicker(!picker)} title="React">
            <SmilePlus size={16} />
          </button>
          {canEdit && (
            <button className="btn-ghost btn-icon" onClick={() => { setDraft(message.content ?? ""); setEditing(true); }} title="Edit">
              <Pencil size={16} />
            </button>
          )}
          {isManager && (
            <button className="btn-ghost btn-icon" onClick={() => pin.mutate()} title={message.isPinned ? "Unpin" : "Pin"}>
              <Pin size={16} />
            </button>
          )}
          {canDelete && (
            <button className="btn-ghost btn-icon" onClick={() => remove.mutate()} title="Delete">
              <Trash2 size={16} />
            </button>
          )}
        </div>
      )}
      {picker && (
        <div className="popover absolute right-4 top-5 z-10 flex gap-1 p-1">
          {QUICK_EMOJI.map((emoji) => {
            const mine = !!message.reactions?.find((r) => r.emoji === emoji)?.reactedByMe;
            return (
              <button key={emoji} className="rounded-full px-1 text-section hover:bg-hover" onClick={() => { react.mutate({ emoji, mine }); setPicker(false); }}>
                {emoji}
              </button>
            );
          })}
        </div>
      )}
    </div>
  );
}
