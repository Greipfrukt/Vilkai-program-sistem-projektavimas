import { useQueryClient, type QueryClient } from "@tanstack/react-query";
import { useEffect, useRef } from "react";
import { useLocation, useNavigate } from "react-router-dom";
import type { Member, Message, Task } from "../api/client";
import { useAuth } from "../hooks/auth";
import { keys, type MessagePages, type PresenceItem } from "../hooks/queries";
import { previewOf } from "../lib/format";
import { realtime, type ServerEvent } from "./connection";
import { noticeStore } from "./notice";
import { typingStore } from "./typing";

function updateMessages(client: QueryClient, channelId: number, update: (pages: MessagePages) => MessagePages) {
  client.setQueriesData<MessagePages>({ queryKey: ["messages", channelId] }, (data) => (data ? update(data) : data));
}

function appendMessage(pages: MessagePages, message: Message): MessagePages {
  const exists = pages.pages.some((page) => page.items.some((m) => m.id === message.id));
  if (exists) return patchMessage(pages, message.id!, () => message);
  const last = pages.pages[pages.pages.length - 1];
  if (!last || last.nextCursor) return pages;
  return { ...pages, pages: [...pages.pages.slice(0, -1), { ...last, items: [...last.items, message] }] };
}

function patchMessage(pages: MessagePages, id: number, patch: (m: Message) => Message): MessagePages {
  return { ...pages, pages: pages.pages.map((page) => ({ ...page, items: page.items.map((m) => (m.id === id ? patch(m) : m)) })) };
}

/** Replaces a changed message and refreshes the quote in every reply to it (spec 2.9: the quote shows the current text). */
export function applyMessageChange(pages: MessagePages, message: Message): MessagePages {
  const quote = { preview: message.isDeleted ? null : previewOf(message.content), isDeleted: !!message.isDeleted };
  return {
    ...pages,
    pages: pages.pages.map((page) => ({
      ...page,
      items: page.items.map((m) => {
        if (m.id === message.id) return message;
        if (m.parentId === message.id && m.parent) return { ...m, parent: { ...m.parent, ...quote } };
        return m;
      }),
    })),
  };
}

export function useRealtime() {
  const client = useQueryClient();
  const userId = useAuth().user?.id;
  const navigate = useNavigate();
  const { pathname } = useLocation();
  const route = useRef({ navigate, pathname });
  useEffect(() => {
    route.current = { navigate, pathname };
  });

  useEffect(() => {
    if (userId === undefined) return;
    const viewing = (path: string) => route.current.pathname === path || route.current.pathname.startsWith(`${path}/`);
    const closeTeam = (teamId: number, notice: string) => {
      client.invalidateQueries({ queryKey: keys.teams });
      client.removeQueries({ queryKey: keys.team(teamId) });
      // Spec 4.1: the client closes the team and tells the user, also when another page is open.
      if (viewing(`/teams/${teamId}`)) route.current.navigate("/", { state: { notice } });
      else noticeStore.show(notice);
    };
    realtime.start();
    const unsubscribe = realtime.subscribe((event: ServerEvent) => {
      const data = event.data;
      const teamId = data.teamId as number | undefined;
      switch (event.event) {
        case "connection.ready":
          ["unread", "notifications", "presence", "messages", "tasks", "channels", "members"].forEach((key) =>
            client.invalidateQueries({ queryKey: [key] }),
          );
          break;
        case "message.created":
          updateMessages(client, data.channelId, (pages) => appendMessage(pages, data.message));
          if (data.message.author) typingStore.stop(data.channelId, data.message.author.id);
          client.invalidateQueries({ queryKey: ["unread"] });
          break;
        case "message.updated":
        case "message.deleted":
          updateMessages(client, data.channelId, (pages) => applyMessageChange(pages, data.message));
          break;
        case "reaction.added":
        case "reaction.removed":
          updateMessages(client, data.channelId, (pages) =>
            patchMessage(pages, data.messageId, (message) => {
              const mine = data.user.id === userId;
              const others = (message.reactions ?? []).filter((r) => r.emoji !== data.emoji);
              const current = (message.reactions ?? []).find((r) => r.emoji === data.emoji);
              if (data.count === 0) return { ...message, reactions: others };
              const reactedByMe = mine ? event.event === "reaction.added" : current?.reactedByMe ?? false;
              const next = { emoji: data.emoji, count: data.count, reactedByMe };
              const reactions = current
                ? (message.reactions ?? []).map((r) => (r.emoji === data.emoji ? next : r))
                : [...(message.reactions ?? []), next];
              return { ...message, reactions };
            }),
          );
          break;
        case "message.pinned":
        case "message.unpinned":
          client.invalidateQueries({ queryKey: keys.pins(data.channelId) });
          updateMessages(client, data.channelId, (pages) =>
            patchMessage(pages, data.message?.id ?? data.messageId, (m) => ({ ...m, isPinned: event.event === "message.pinned" })),
          );
          break;
        case "typing.started":
          if (data.user.id !== userId) typingStore.start(data.channelId, data.user);
          break;
        case "typing.stopped":
          typingStore.stop(data.channelId, data.userId);
          break;
        case "presence.changed":
          // Spec 7.3: presence is loaded once (and after every connection.ready), then kept current from events.
          client.setQueryData<PresenceItem[]>(keys.presence(data.teamId), (items) => {
            if (!items) return items;
            const others = items.filter((p) => p.id !== data.userId);
            if (data.status !== "ONLINE") return others;
            const known = items.find((p) => p.id === data.userId) ??
              client.getQueryData<Member[]>(keys.members(data.teamId))?.find((m) => m.id === data.userId);
            if (!known) {
              client.invalidateQueries({ queryKey: keys.presence(data.teamId) });
              return items;
            }
            return [...others, { id: data.userId, tag: known.tag, displayName: known.displayName, status: "ONLINE", availability: data.availability }];
          });
          break;
        case "channel.created":
        case "channel.updated":
        case "channel.deleted":
        case "channel.joined":
        case "channel.left":
          client.invalidateQueries({ queryKey: ["channels"] });
          client.invalidateQueries({ queryKey: ["unread"] });
          if ((event.event === "channel.deleted" || event.event === "channel.left") && viewing(`/teams/${teamId}/channels/${data.channelId}`)) {
            route.current.navigate(`/teams/${teamId}`, { replace: true });
          }
          break;
        case "member.joined":
        case "member.left":
        case "member.role_changed":
        case "user.updated":
          client.invalidateQueries({ queryKey: ["members"] });
          client.invalidateQueries({ queryKey: ["team"] });
          client.invalidateQueries({ queryKey: keys.teams });
          break;
        case "member.removed":
          if (data.teamName) {
            closeTeam(data.teamId, `You were removed from ${data.teamName}`);
          } else {
            client.invalidateQueries({ queryKey: ["members"] });
          }
          break;
        case "team.updated":
          client.invalidateQueries({ queryKey: ["team"] });
          client.invalidateQueries({ queryKey: keys.teams });
          break;
        case "team.deleted":
          closeTeam(data.teamId, "The team was deleted");
          break;
        case "task.created":
        case "task.updated":
          client.setQueryData<Task[]>(keys.tasks(data.task.teamId), (tasks) =>
            tasks ? [data.task, ...tasks.filter((t) => t.id !== data.task.id)] : tasks,
          );
          break;
        case "task.deleted":
          client.setQueryData<Task[]>(keys.tasks(data.teamId), (tasks) => tasks?.filter((t) => t.id !== data.taskId));
          break;
        case "notification.created":
        case "notification.read":
          if (teamId) client.invalidateQueries({ queryKey: keys.notifications(teamId) });
          break;
        case "readstate.updated":
          client.invalidateQueries({ queryKey: ["unread"] });
          break;
      }
    });
    return () => {
      unsubscribe();
      realtime.stop();
    };
  }, [client, userId]);
}
