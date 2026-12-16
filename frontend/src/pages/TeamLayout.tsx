import { useMutation, useQueryClient } from "@tanstack/react-query";
import { Plus, Settings, SquareCheckBig, Users } from "lucide-react";
import { useEffect, useRef, useState, type FormEvent } from "react";
import { Navigate, NavLink, Outlet, useNavigate, useOutletContext } from "react-router-dom";
import { api, unwrap, type Availability, type Channel, type Member } from "../api/client";
import NotificationBell from "../components/NotificationBell";
import TeamRail from "../components/TeamRail";
import { ChannelIcon, CloseButton, ContentPanel, CopyButton, ErrorPage, ErrorText, errorKind, Field, Hint, InviteCode, Modal } from "../components/ui";
import { AVAILABILITY_LABELS, badge } from "../lib/format";
import { keys, useChannels, useMembers, usePresence, useTeam, useUnread } from "../hooks/queries";
import { useNumberParam, useTeamContext, type ShellContext, type TeamContext } from "../hooks/team";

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
          <div className="mb-3 max-h-40 overflow-y-auto rounded-control border border-line p-2">
            {members.map((m) => (
              <label key={m.id} className="flex items-center gap-2 text-body">
                <input
                  type="checkbox"
                  checked={memberIds.includes(m.id!)}
                  onChange={(e) => setMemberIds(e.target.checked ? [...memberIds, m.id!] : memberIds.filter((id) => id !== m.id))}
                />
                {m.displayName} <span className="text-muted">@{m.tag}</span>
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
      className={`nav-item ${unread ? "font-semibold text-ink" : ""}`}
    >
      <ChannelIcon type={channel.type} />
      <span className="min-w-0 flex-1 truncate">{channel.name}</span>
      {unread > 0 && <span className="count">{badge(unread)}</span>}
    </NavLink>
  );
}

function InvitePeople({ teamId, onClose }: { teamId: number; onClose: () => void }) {
  const client = useQueryClient();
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
  return (
    <Modal title="Invite people" onClose={onClose}>
      <p className="mb-3 text-body text-muted">Share this code. Anyone with it can join as a Member for the next 7 days.</p>
      {code ? (
        <div className="flex items-center gap-2">
          <InviteCode code={code} />
          <CopyButton text={code} />
        </div>
      ) : (
        !create.error && <Hint>Creating a code…</Hint>
      )}
      <ErrorText error={create.error} />
      <p className="mt-3 caption">Codes can be revoked in Team settings.</p>
    </Modal>
  );
}

function MemberRow({ member, availability, online }: { member: Member; availability?: Availability; online: boolean }) {
  // "Available" is what the green dot already says, so only the exceptions are spelled out.
  const note = online && availability && availability !== "AVAILABLE" ? AVAILABILITY_LABELS[availability] : null;
  const role = member.role === "OWNER" ? "Owner" : member.role === "ADMIN" ? "Admin" : null;
  return (
    <div className="flex h-7 items-center gap-2 px-2 text-body text-muted" title={`@${member.tag}`}>
      <span className="flex w-4 shrink-0 justify-center">
        <span className={`h-2 w-2 rounded-full ${online ? "bg-online" : "border border-muted"}`} />
      </span>
      <span className={`min-w-0 truncate ${online ? "text-ink" : ""}`}>{member.displayName}</span>
      {note && <span className="shrink-0 caption">{note}</span>}
      {role && <span className="ml-auto shrink-0 caption">{role}</span>}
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
  const { navOpen, closeNav } = useOutletContext<ShellContext>();

  if (error) {
    return (
      <ContentPanel>
        {errorKind(error) === "no-access" ? <ErrorPage kind="no-access" /> : <ErrorPage kind="server" onRetry={() => void refetch()} />}
      </ContentPanel>
    );
  }
  if (!team) return <ContentPanel><Hint className="page" /></ContentPanel>;

  const isManager = team.myRole === "OWNER" || team.myRole === "ADMIN";
  const context: TeamContext = { team, isManager, isOwner: team.myRole === "OWNER" };
  const unreadById = new Map(unread.map((u) => [u.channelId, u.unreadCount ?? 0]));
  const online = new Map(presence.map((p) => [p.id, p.availability]));
  const onlineMembers = members.filter((m) => online.has(m.id!));
  const offlineMembers = members.filter((m) => !online.has(m.id!));

  return (
    <div className="flex h-full">
      {navOpen && <div className="fixed inset-0 z-30 bg-black/40 md:hidden" onClick={closeNav} aria-hidden="true" />}
      <div
        className={`frame bg-blue-950 fixed inset-y-0 left-0 z-30 flex max-w-[85vw] transition-transform md:static md:z-auto md:max-w-none md:translate-x-0 ${
          navOpen ? "visible translate-x-0" : "invisible -translate-x-full md:visible"
        }`}
      >
        {/* On larger screens the rail belongs to the app shell. */}
        {navOpen && <TeamRail currentId={teamId} className="flex md:hidden" />}
        <aside className="square-buttons flex w-64 min-w-0 flex-col rounded-tl-frame bg-blue-900 text-ink">
          <div className="flex h-12 shrink-0 items-center justify-between gap-2 pl-4 pr-3">
            <h2 className="section-title truncate">{team.name}</h2>
            <div className="flex items-center gap-1">
              <NotificationBell teamId={teamId} />
              <CloseButton className="md:hidden" label="Close navigation" onClick={closeNav} />
            </div>
          </div>
          <div className="flex min-h-0 flex-1 flex-col gap-5 overflow-y-auto px-2 pb-4 pt-1">
            <nav className="flex flex-col gap-0.5">
              <NavLink to={`/teams/${teamId}/tasks`} className="nav-item">
                <SquareCheckBig size={16} /> Task board
              </NavLink>
              <NavLink to={`/teams/${teamId}/settings`} className="nav-item">
                {isManager ? <Settings size={16} /> : <Users size={16} />}
                {isManager ? "Team settings" : "Members"}
              </NavLink>
            </nav>
            <div>
              <div className="flex h-7 items-center justify-between pl-2 caption font-medium">
                Channels
                {isManager && (
                  <button className="btn-ghost btn-icon" onClick={() => setCreating(true)} aria-label="Create channel">
                    <Plus size={16} />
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
              <div className="flex h-7 items-center px-2 caption font-medium">Online — {onlineMembers.length}</div>
              {onlineMembers.map((m) => (
                <MemberRow key={m.id} member={m} online availability={online.get(m.id!)} />
              ))}
              <div className="mt-3 flex h-7 items-center px-2 caption font-medium">Offline — {offlineMembers.length}</div>
              {offlineMembers.map((m) => (
                <MemberRow key={m.id} member={m} online={false} />
              ))}
              {isManager && (
                <button className="nav-item mt-1 w-full" onClick={() => setInviting(true)}>
                  <Plus size={16} /> Invite people
                </button>
              )}
            </div>
          </div>
        </aside>
      </div>
      <section className="min-w-0 flex-1">
        <Outlet context={context} />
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
  if (!general) return <Hint className="page" />;
  return <Navigate to={`/teams/${team.id}/channels/${general.id}`} replace />;
}
