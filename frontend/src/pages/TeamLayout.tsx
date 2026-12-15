import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useEffect, useRef, useState, type FormEvent } from "react";
import { Link, Navigate, NavLink, Outlet, useLocation, useNavigate } from "react-router-dom";
import { api, unwrap, type Channel, type Member } from "../api/client";
import NotificationBell from "../components/NotificationBell";
import SearchBox from "../components/SearchBox";
import { ErrorPage, ErrorText, errorKind, Field, Modal, RoleBadge } from "../components/ui";
import { badge } from "../lib/format";
import { keys, useChannels, useMembers, usePresence, useTeam, useTeams, useUnread } from "../hooks/queries";
import { useNumberParam, useTeamContext, type TeamContext } from "../hooks/team";

function CreateChannel({ teamId, onClose }: { teamId: number; onClose: () => void }) {
  const client = useQueryClient();
  const navigate = useNavigate();
  const { data: members = [] } = useMembers(teamId);
  const [name, setName] = useState("");
  const [type, setType] = useState<"PUBLIC" | "PRIVATE">("PUBLIC");
  const [memberIds, setMemberIds] = useState<number[]>([]);
  const create = useMutation({
    mutationFn: () =>
      unwrap(api.POST("/teams/{teamId}/channels", { params: { path: { teamId } }, body: { name, type, memberIds: type === "PRIVATE" ? memberIds : [] } })),
    onSuccess: (channel) => {
      client.invalidateQueries({ queryKey: keys.channels(teamId) });
      onClose();
      // Open the new channel (wireframe 4.7), so the next message is not sent to the previous one.
      navigate(`/teams/${teamId}/channels/${channel.id}`);
    },
  });
  const submit = (event: FormEvent) => {
    event.preventDefault();
    create.mutate();
  };
  return (
    <Modal title="Create channel" onClose={onClose}>
      <form onSubmit={submit}>
        <Field label="Name">
          <input className="input" value={name} onChange={(e) => setName(e.target.value)} maxLength={50} required autoFocus />
        </Field>
        <Field label="Type (cannot be changed later)">
          <select className="input" value={type} onChange={(e) => setType(e.target.value as "PUBLIC" | "PRIVATE")}>
            <option value="PUBLIC">Public: every team member</option>
            <option value="PRIVATE">Private: only added members</option>
          </select>
        </Field>
        {type === "PRIVATE" && (
          <div className="mb-3 max-h-40 overflow-y-auto rounded border border-slate-200 p-2">
            {members.map((m) => (
              <label key={m.id} className="flex items-center gap-2 text-sm">
                <input
                  type="checkbox"
                  checked={memberIds.includes(m.id!)}
                  onChange={(e) => setMemberIds(e.target.checked ? [...memberIds, m.id!] : memberIds.filter((id) => id !== m.id))}
                />
                {m.displayName} <span className="text-slate-400">@{m.tag}</span>
              </label>
            ))}
          </div>
        )}
        <button className="btn-primary" disabled={create.isPending}>
          Create
        </button>
        <ErrorText error={create.error} />
      </form>
    </Modal>
  );
}

function ChannelLink({ teamId, channel, unread }: { teamId: number; channel: Channel; unread: number }) {
  return (
    <NavLink
      to={`/teams/${teamId}/channels/${channel.id}`}
      className={({ isActive }) =>
        `flex items-center justify-between rounded px-2 py-1 text-sm ${isActive ? "bg-indigo-600 text-white" : "text-slate-200 hover:bg-slate-700"} ${unread ? "font-semibold" : ""}`
      }
    >
      <span className="truncate">
        {channel.type === "PRIVATE" ? "🔒 " : "# "}
        {channel.name}
      </span>
      {unread > 0 && <span className="rounded-full bg-red-500 px-1.5 text-xs text-white">{badge(unread, 99)}</span>}
    </NavLink>
  );
}

function InvitePeople({ teamId, onClose }: { teamId: number; onClose: () => void }) {
  const client = useQueryClient();
  const [copied, setCopied] = useState(false);
  const create = useMutation({
    mutationFn: () => unwrap(api.POST("/teams/{teamId}/invites", { params: { path: { teamId } } })),
    onSuccess: () => client.invalidateQueries({ queryKey: ["invites", teamId] }),
  });
  const { mutate } = create;
  const started = useRef(false);
  useEffect(() => {
    // Once per dialog, also under StrictMode's double effects in development.
    if (started.current) return;
    started.current = true;
    mutate();
  }, [mutate]);
  const code = create.data?.code;
  const copy = async () => {
    if (!code) return;
    await navigator.clipboard?.writeText(code).catch(() => undefined);
    setCopied(true);
  };
  return (
    <Modal title="Invite people" onClose={onClose}>
      <p className="mb-3 text-sm text-slate-600">Share this code. Anyone with it can join as a Member for the next 7 days.</p>
      {code ? (
        <div className="flex items-center gap-2">
          <code className="flex-1 rounded bg-slate-100 px-3 py-2 text-center text-lg tracking-widest">{code.replace(/(.{4})/, "$1-")}</code>
          <button className="btn-secondary" onClick={copy}>
            {copied ? "Copied" : "Copy"}
          </button>
        </div>
      ) : (
        !create.error && <p className="text-sm text-slate-500">Creating a code…</p>
      )}
      <ErrorText error={create.error} />
      <p className="mt-3 text-xs text-slate-500">Codes can be revoked in Team settings.</p>
    </Modal>
  );
}

function TeamRail({ currentId }: { currentId: number }) {
  const { data: teams = [] } = useTeams();
  return (
    <nav aria-label="Teams" className="flex w-14 shrink-0 flex-col items-center gap-2 overflow-y-auto bg-slate-900 py-3">
      {teams.map((team) => (
        <Link
          key={team.id}
          to={`/teams/${team.id}`}
          title={team.name}
          aria-label={team.name}
          aria-current={team.id === currentId ? "page" : undefined}
          className={`flex h-10 w-10 items-center justify-center rounded-lg text-sm font-semibold ${
            team.id === currentId ? "bg-indigo-600 text-white" : "bg-slate-700 text-slate-200 hover:bg-slate-600"
          }`}
        >
          {initials(team.name ?? "")}
        </Link>
      ))}
      <Link to="/" title="Create or join a team" aria-label="Create or join a team" className="flex h-10 w-10 items-center justify-center rounded-lg border border-dashed border-slate-500 text-lg text-slate-300 hover:bg-slate-700">
        +
      </Link>
    </nav>
  );
}

function initials(name: string): string {
  const words: string[] = name.match(/[\p{L}\p{N}]+/gu) ?? [];
  const [first = "", second = ""] = words;
  const letters = second ? [...first].slice(0, 1).concat([...second].slice(0, 1)) : [...first].slice(0, 2);
  return letters.join("").toUpperCase() || "?";
}

function MemberRow({ member, availability, online }: { member: Member; availability?: string | null; online: boolean }) {
  return (
    <div className="flex items-center gap-2 py-0.5 text-sm">
      <span className={`h-2 w-2 shrink-0 rounded-full ${online ? "bg-emerald-400" : "bg-slate-500"}`} />
      <span className={`truncate ${online ? "" : "text-slate-400"}`}>{member.displayName}</span>
      {member.role && member.role !== "MEMBER" && <RoleBadge role={member.role} />}
      {online && availability && <span className="truncate text-xs text-slate-400">{availability.toLowerCase().replaceAll("_", " ")}</span>}
    </div>
  );
}

export default function TeamLayout() {
  const teamId = useNumberParam("teamId");
  const { data: team, error, refetch } = useTeam(teamId);
  const { data: channels = [] } = useChannels(teamId);
  const { data: unread = [] } = useUnread(teamId);
  const { data: members = [] } = useMembers(teamId);
  const { data: presence = [] } = usePresence(teamId);
  const [creating, setCreating] = useState(false);
  const [inviting, setInviting] = useState(false);
  const [navOpen, setNavOpen] = useState(false);
  const { pathname } = useLocation();

  // On phones the sidebar is a drawer; close it whenever the user goes somewhere.
  useEffect(() => setNavOpen(false), [pathname]);

  if (error) return errorKind(error) === "no-access" ? <ErrorPage kind="no-access" /> : <ErrorPage kind="server" onRetry={() => void refetch()} />;
  if (!team) return <div className="p-6 text-slate-500">Loading…</div>;

  const isManager = team.myRole === "OWNER" || team.myRole === "ADMIN";
  const context: TeamContext = { team, isManager, isOwner: team.myRole === "OWNER" };
  const unreadById = new Map(unread.map((u) => [u.channelId, u.unreadCount ?? 0]));
  const online = new Map(presence.map((p) => [p.id, p.availability]));
  const onlineMembers = members.filter((m) => online.has(m.id!));
  const offlineMembers = members.filter((m) => !online.has(m.id!));
  const totalUnread = unread.reduce((sum, u) => sum + (u.unreadCount ?? 0), 0);

  return (
    <div className="relative flex h-full">
      {navOpen && <div className="fixed inset-0 z-30 bg-slate-900/50 md:hidden" onClick={() => setNavOpen(false)} aria-hidden="true" />}
      <div
        className={`fixed inset-y-0 left-0 z-40 flex max-w-[85vw] transition-transform md:static md:z-auto md:max-w-none md:translate-x-0 ${
          navOpen ? "visible translate-x-0" : "invisible -translate-x-full md:visible"
        }`}
      >
        <TeamRail currentId={teamId} />
        <aside className="flex w-64 min-w-0 flex-col gap-4 overflow-y-auto bg-slate-800 p-3 text-slate-100">
          <div className="flex items-center justify-between gap-2">
            <h2 className="truncate text-lg font-bold">{team.name}</h2>
            <div className="flex items-center gap-1">
              <NotificationBell teamId={teamId} />
              <button className="rounded p-1 hover:bg-slate-700 md:hidden" onClick={() => setNavOpen(false)} aria-label="Close navigation">
                ✕
              </button>
            </div>
          </div>
          <nav className="flex flex-col gap-0.5 text-sm">
            <NavLink to={`/teams/${teamId}/tasks`} className={({ isActive }) => `rounded px-2 py-1 ${isActive ? "bg-indigo-600" : "hover:bg-slate-700"}`}>
              ✅ Task board
            </NavLink>
            <NavLink to={`/teams/${teamId}/settings`} className={({ isActive }) => `rounded px-2 py-1 ${isActive ? "bg-indigo-600" : "hover:bg-slate-700"}`}>
              {isManager ? "⚙️ Team settings" : "👥 Members"}
            </NavLink>
          </nav>
          <div>
            <div className="mb-1 flex items-center justify-between text-xs uppercase tracking-wide text-slate-400">
              Channels
              {isManager && (
                <button className="rounded px-1 text-base text-slate-300 hover:bg-slate-700" onClick={() => setCreating(true)} aria-label="Create channel">
                  +
                </button>
              )}
            </div>
            <div className="flex flex-col gap-0.5">
              {channels.map((channel) => (
                <ChannelLink key={channel.id} teamId={teamId} channel={channel} unread={unreadById.get(channel.id!) ?? 0} />
              ))}
            </div>
          </div>
          <div>
            <div className="mb-1 text-xs uppercase tracking-wide text-slate-400">Members — {members.length}</div>
            <div className="mb-1 mt-2 text-[11px] uppercase tracking-wide text-slate-500">Online — {onlineMembers.length}</div>
            {onlineMembers.map((m) => (
              <MemberRow key={m.id} member={m} online availability={online.get(m.id!)} />
            ))}
            <div className="mb-1 mt-2 text-[11px] uppercase tracking-wide text-slate-500">Offline — {offlineMembers.length}</div>
            {offlineMembers.map((m) => (
              <MemberRow key={m.id} member={m} online={false} />
            ))}
            {isManager && (
              <button className="mt-3 w-full rounded border border-dashed border-slate-500 px-2 py-1 text-sm text-slate-300 hover:bg-slate-700" onClick={() => setInviting(true)}>
                Invite people
              </button>
            )}
          </div>
        </aside>
      </div>
      <section className="flex min-w-0 flex-1 flex-col">
        <div className="flex items-center gap-2 border-b border-slate-200 bg-white px-2 py-2 sm:px-4">
          <button className="relative rounded px-2 py-1 text-lg hover:bg-slate-100 md:hidden" onClick={() => setNavOpen(true)} aria-label="Open navigation">
            ☰
            {totalUnread > 0 && <span className="absolute right-0 top-0 h-2 w-2 rounded-full bg-red-500" />}
          </button>
          <SearchBox teamId={teamId} />
        </div>
        <div className="min-h-0 flex-1">
          <Outlet context={context} />
        </div>
      </section>
      {creating && <CreateChannel teamId={teamId} onClose={() => setCreating(false)} />}
      {inviting && <InvitePeople teamId={teamId} onClose={() => setInviting(false)} />}
    </div>
  );
}

export function TeamHome() {
  const { team } = useTeamContext();
  const { data: channels = [] } = useChannels(team.id!);
  const general = channels.find((c) => c.isDefault);
  if (!general) return <div className="p-6 text-slate-500">Loading…</div>;
  return <Navigate to={`/teams/${team.id}/channels/${general.id}`} replace />;
}
