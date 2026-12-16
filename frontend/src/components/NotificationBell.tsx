import { useMutation, useQueryClient } from "@tanstack/react-query";
import { Bell } from "lucide-react";
import { useLayoutEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { useNavigate } from "react-router-dom";
import { api, unwrap, type NotificationItem } from "../api/client";
import { useMe } from "../hooks/auth";
import { useDismiss } from "../hooks/dismiss";
import { keys, useNotifications } from "../hooks/queries";
import { Hint } from "./ui";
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

  const toggle = () => setOpen(!open);

  useLayoutEffect(() => {
    if (!open) return;
    const place = () => {
      const rect = button.current?.getBoundingClientRect();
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
  useDismiss(open, () => setOpen(false), panel, button);

  const unread = data?.unreadCount ?? 0;
  return (
    <div className="relative">
      <button ref={button} className="btn-ghost btn-icon relative" onClick={toggle} aria-label="Notifications" aria-expanded={open}>
        <Bell size={18} />
        {unread > 0 && <span className="count absolute -right-1.5 -top-1.5 min-w-4 px-1 py-0">{badge(unread)}</span>}
      </button>
      {open && createPortal(
        <div
          ref={panel}
          role="dialog"
          aria-label="Notifications"
          className="popover fixed z-50 w-80 max-w-[calc(100vw-1rem)]"
          style={{ top: position.top, left: position.left, width: Math.min(PANEL_WIDTH, window.innerWidth - 16) }}
        >
          <div className="flex items-center justify-between border-b border-line px-3 py-2">
            <span className="font-semibold">Notifications</span>
            <button className="link text-caption" onClick={() => readAll.mutate()}>
              Mark all as read
            </button>
          </div>
          <ul className="max-h-96 overflow-y-auto">
            {(data?.items ?? []).length === 0 && <li><Hint className="p-3">Nothing yet.</Hint></li>}
            {(data?.items ?? []).map((item) => (
              <li key={item.id}>
                <button className={`row ${item.isRead ? "" : "bg-accent-wash"}`} onClick={() => openItem(item)}>
                  <div className="font-semibold">{describe(item)}</div>
                  <div className="truncate text-muted">{item.preview ?? "Message deleted"}</div>
                  <div className="caption">{formatDateTime(item.createdAt!, me)}</div>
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
