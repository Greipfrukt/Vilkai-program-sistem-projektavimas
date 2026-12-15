import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { useNavigate } from "react-router-dom";
import { api, unwrap, type NotificationItem } from "../api/client";
import { useMe } from "../hooks/auth";
import { keys, useNotifications } from "../hooks/queries";
import { badge, formatDateTime, STATUS_LABELS } from "../lib/format";

function describe(item: NotificationItem): string {
  const actor = item.actor?.displayName ?? "System";
  switch (item.type) {
    case "MENTION":
      return `${actor} mentioned you`;
    case "CHANNEL_MENTION":
      return `${actor} notified the channel`;
    case "REPLY":
      return `${actor} replied to you`;
    case "TASK_ASSIGNED":
      return `${actor} assigned you a task`;
    default:
      return `${actor} moved a task to ${STATUS_LABELS[item.taskStatus ?? "OPEN"]}`;
  }
}

export default function NotificationBell({ teamId }: { teamId: number }) {
  const me = useMe();
  const [open, setOpen] = useState(false);
  const [position, setPosition] = useState<{ top: number; left: number } | null>(null);
  const button = useRef<HTMLButtonElement>(null);
  const panel = useRef<HTMLDivElement>(null);
  const { data } = useNotifications(teamId);
  const client = useQueryClient();
  const navigate = useNavigate();
  const refresh = () => client.invalidateQueries({ queryKey: keys.notifications(teamId) });
  const readAll = useMutation({
    mutationFn: () => unwrap(api.POST("/teams/{teamId}/notifications/read-all", { params: { path: { teamId } } })),
    onSuccess: refresh,
  });

  const openItem = async (item: NotificationItem) => {
    setOpen(false);
    if (!item.isRead) await api.PATCH("/notifications/{notificationId}", { params: { path: { notificationId: item.id! } }, body: { isRead: true } });
    refresh();
    if (item.taskId) navigate(`/teams/${teamId}/tasks?task=${item.taskId}`);
    else navigate(`/teams/${teamId}/channels/${item.channelId}?around=${item.messageId}`);
  };

  // The panel is wider than the sidebar that holds the bell and the sidebar scrolls, so it is rendered in a
  // portal with fixed positioning next to the bell instead of inside the sidebar, where it would be clipped.
  useLayoutEffect(() => {
    if (!open) return;
    const place = () => {
      const rect = button.current?.getBoundingClientRect();
      if (!rect) return;
      const width = Math.min(320, window.innerWidth - 16);
      setPosition({ top: rect.bottom + 8, left: Math.max(8, Math.min(rect.left, window.innerWidth - width - 8)) });
    };
    place();
    window.addEventListener("resize", place);
    window.addEventListener("scroll", place, true);
    return () => {
      window.removeEventListener("resize", place);
      window.removeEventListener("scroll", place, true);
    };
  }, [open]);
  useEffect(() => {
    if (!open) return;
    const close = (event: MouseEvent | KeyboardEvent) => {
      if (event instanceof KeyboardEvent ? event.key === "Escape" : !panel.current?.contains(event.target as Node) && !button.current?.contains(event.target as Node)) {
        setOpen(false);
      }
    };
    document.addEventListener("mousedown", close);
    document.addEventListener("keydown", close);
    return () => {
      document.removeEventListener("mousedown", close);
      document.removeEventListener("keydown", close);
    };
  }, [open]);

  const unread = data?.unreadCount ?? 0;
  return (
    <div className="relative">
      <button ref={button} className="relative rounded p-1 hover:bg-slate-700" onClick={() => setOpen(!open)} aria-label="Notifications" aria-expanded={open}>
        🔔
        {unread > 0 && <span className="absolute -right-1 -top-1 rounded-full bg-red-500 px-1 text-xs text-white">{badge(unread, 9)}</span>}
      </button>
      {open && position && createPortal(
        <div
          ref={panel}
          role="dialog"
          aria-label="Notifications"
          className="fixed z-50 w-80 max-w-[calc(100vw-1rem)] rounded-lg border border-slate-200 bg-white text-slate-800 shadow-xl"
          style={{ top: position.top, left: position.left }}
        >
          <div className="flex items-center justify-between border-b border-slate-100 px-3 py-2">
            <span className="font-semibold">Notifications</span>
            <button className="text-xs text-indigo-600 hover:underline" onClick={() => readAll.mutate()}>
              Mark all as read
            </button>
          </div>
          <ul className="max-h-96 overflow-y-auto">
            {(data?.items ?? []).length === 0 && <li className="p-3 text-sm text-slate-500">Nothing yet.</li>}
            {(data?.items ?? []).map((item) => (
              <li key={item.id}>
                <button className={`block w-full px-3 py-2 text-left text-sm hover:bg-slate-50 ${item.isRead ? "" : "bg-indigo-50"}`} onClick={() => openItem(item)}>
                  <div className="font-medium">{describe(item)}</div>
                  <div className="truncate text-slate-500">{item.preview ?? "Message deleted"}</div>
                  <div className="text-xs text-slate-400">{formatDateTime(item.createdAt!, me)}</div>
                </button>
              </li>
            ))}
          </ul>
        </div>,
        document.body,
      )}
    </div>
  );
}
