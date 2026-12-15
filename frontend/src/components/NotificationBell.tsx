import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { useNavigate } from "react-router-dom";
import { api, unwrap, type NotificationItem } from "../api/client";
import { useMe } from "../hooks/auth";
import { keys, useNotifications } from "../hooks/queries";
import { badge, formatDateTime, STATUS_LABELS } from "../lib/format";

const PANEL_WIDTH = 320;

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
  const [position, setPosition] = useState({ top: 0, left: 0 });
  const trigger = useRef<HTMLButtonElement>(null);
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

  const toggle = () => setOpen(!open);

  useLayoutEffect(() => {
    if (!open) return;
    const place = () => {
      const rect = trigger.current?.getBoundingClientRect();
      if (!rect) return;
      const width = Math.min(PANEL_WIDTH, window.innerWidth - 16);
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
    const close = () => setOpen(false);
    const onPointer = (event: PointerEvent) => {
      const target = event.target as Node;
      if (!panel.current?.contains(target) && !trigger.current?.contains(target)) close();
    };
    const onKey = (event: KeyboardEvent) => event.key === "Escape" && close();
    document.addEventListener("pointerdown", onPointer);
    document.addEventListener("keydown", onKey);
    return () => {
      document.removeEventListener("pointerdown", onPointer);
      document.removeEventListener("keydown", onKey);
    };
  }, [open]);

  const unread = data?.unreadCount ?? 0;
  return (
    <div className="relative">
      <button className="relative rounded p-1 hover:bg-slate-700" ref={trigger} onClick={toggle} aria-label="Notifications" aria-expanded={open}>
        🔔
        {unread > 0 && <span className="absolute -right-1 -top-1 rounded-full bg-red-500 px-1 text-xs text-white">{badge(unread, 9)}</span>}
      </button>
      {open && createPortal(
        <div
          ref={panel}
          role="dialog"
          aria-label="Notifications"
          className="fixed z-50 w-80 max-w-[calc(100vw-1rem)] rounded-lg border border-slate-200 bg-white text-slate-800 shadow-xl"
          style={{ top: position.top, left: position.left, width: Math.min(PANEL_WIDTH, window.innerWidth - 16) }}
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
