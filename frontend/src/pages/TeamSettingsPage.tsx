import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { useNavigate } from "react-router-dom";
import { api, unwrap, type Channel, type Member } from "../api/client";
import { Avatar, ChannelIcon, CopyButton, ErrorText, Hint, InviteCode, Modal, RoleBadge } from "../components/ui";
import { useMe } from "../hooks/auth";
import { keys, useMembers } from "../hooks/queries";
import { useTeamContext } from "../hooks/team";
import { formatDateTime } from "../lib/format";

function useAction() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (run: () => Promise<unknown>) => run(),
    onSuccess: () => ["team", "teams", "members", "invites", "channels", "channel-members"].forEach((key) => client.invalidateQueries({ queryKey: [key] })),
  });
}

function ConfirmByName({ title, teamName, action, onConfirm, onClose }: { title: string; teamName: string; action: string; onConfirm: () => void; onClose: () => void }) {
  const [typed, setTyped] = useState("");
  return (
    <Modal title={title} onClose={onClose}>
      <p className="mb-2 text-body text-muted">
        Type <strong>{teamName}</strong> to confirm.
      </p>
      <input className="input mb-3" value={typed} onChange={(e) => setTyped(e.target.value)} autoFocus />
      <button className="btn-danger" disabled={typed !== teamName} onClick={onConfirm}>
        {action}
      </button>
    </Modal>
  );
}

function MembersSection({ members, action }: { members: Member[]; action: ReturnType<typeof useAction> }) {
  const { team, isOwner } = useTeamContext();
  const me = useMe();
  const teamId = team.id!;
  const [transferTo, setTransferTo] = useState<Member | null>(null);
  return (
    <section className="card">
      <h2 className="section-title mb-3">Members ({members.length})</h2>
      <ul className="divide-y divide-line">
        {members.map((m) => (
          <li key={m.id} className="flex flex-wrap items-center gap-x-2 gap-y-1 py-2 text-body">
            <Avatar id={m.id} name={m.displayName ?? "?"} />
            <span className="font-medium">{m.displayName}</span>
            <span className="text-muted">@{m.tag}</span>
            <RoleBadge role={m.role ?? "MEMBER"} />
            <span className="caption">joined {formatDateTime(m.joinedAt!, me)}</span>
            {isOwner && m.role !== "OWNER" && (
              <span className="ml-auto flex flex-wrap gap-1">
                <button
                  className="btn-secondary"
                  onClick={() =>
                    action.mutate(() =>
                      unwrap(api.PATCH("/teams/{teamId}/members/{userId}", { params: { path: { teamId, userId: m.id! } }, body: { role: m.role === "ADMIN" ? "MEMBER" : "ADMIN" } })),
                    )
                  }
                >
                  {m.role === "ADMIN" ? "Demote" : "Promote to Admin"}
                </button>
                {m.role === "ADMIN" && (
                  <button className="btn-secondary" onClick={() => setTransferTo(m)}>
                    Make Owner
                  </button>
                )}
                <button className="btn-danger" onClick={() => action.mutate(() => unwrap(api.DELETE("/teams/{teamId}/members/{userId}", { params: { path: { teamId, userId: m.id! } } })))}>
                  Remove
                </button>
              </span>
            )}
          </li>
        ))}
      </ul>
      {transferTo && (
        <ConfirmByName
          title={`Transfer ownership to ${transferTo.displayName}`}
          teamName={team.name!}
          action="Transfer ownership"
          onClose={() => setTransferTo(null)}
          onConfirm={() => {
            action.mutate(() => unwrap(api.POST("/teams/{teamId}/transfer-ownership", { params: { path: { teamId } }, body: { userId: transferTo.id! } })));
            setTransferTo(null);
          }}
        />
      )}
    </section>
  );
}

function InvitesSection({ action }: { action: ReturnType<typeof useAction> }) {
  const { team } = useTeamContext();
  const me = useMe();
  const teamId = team.id!;
  const { data: invites = [] } = useQuery({
    queryKey: keys.invites(teamId),
    queryFn: () => unwrap(api.GET("/teams/{teamId}/invites", { params: { path: { teamId } } })).then((r) => r.items ?? []),
  });
  return (
    <section className="card">
      <div className="mb-3 flex items-center justify-between">
        <h2 className="section-title">Invite codes</h2>
        <button className="btn-primary" onClick={() => action.mutate(() => unwrap(api.POST("/teams/{teamId}/invites", { params: { path: { teamId } }, body: {} })))}>
          New invite
        </button>
      </div>
      {invites.length === 0 && <Hint>No active invites. Codes are valid for 7 days.</Hint>}
      <ul className="divide-y divide-line">
        {invites.map((invite) => (
          <li key={invite.id} className="flex flex-wrap items-center gap-x-3 gap-y-1 py-2 text-body">
            <InviteCode code={invite.code!} />
            <span className="caption">expires {formatDateTime(invite.expiresAt!, me)}</span>
            <span className="ml-auto flex gap-1">
              <CopyButton text={invite.code!} />
              <button
                className="btn-danger"
                onClick={() => action.mutate(() => unwrap(api.DELETE("/teams/{teamId}/invites/{inviteId}", { params: { path: { teamId, inviteId: invite.id! } } })))}
              >
                Revoke
              </button>
            </span>
          </li>
        ))}
      </ul>
    </section>
  );
}

function ChannelMembers({ channel, members, action, onClose }: { channel: Channel; members: Member[]; action: ReturnType<typeof useAction>; onClose: () => void }) {
  const channelId = channel.id!;
  const { data } = useQuery({
    queryKey: keys.channelMembers(channelId),
    // The endpoint is paginated: read every page, so members past the first page are not offered "Add".
    queryFn: async () => {
      const items = [];
      let cursor: string | undefined;
      do {
        const page = await unwrap(api.GET("/channels/{channelId}/members", { params: { path: { channelId }, query: { limit: 50, cursor } } }));
        items.push(...(page.items ?? []));
        cursor = page.nextCursor ?? undefined;
      } while (cursor);
      return { items };
    },
  });
  const inChannel = new Set<number | undefined>((data?.items ?? []).map((u) => u.id));
  return (
    <Modal title={`Members of ${channel.name}`} onClose={onClose}>
      <ul className="max-h-96 divide-y divide-line overflow-y-auto">
        {members.map((m) => (
          <li key={m.id} className="flex items-center justify-between py-1.5 text-body">
            <span className="flex min-w-0 items-center gap-2">
              <Avatar id={m.id} name={m.displayName ?? "?"} />
              {m.displayName} <span className="text-muted">@{m.tag}</span>
            </span>
            {inChannel.has(m.id) ? (
              <button className="btn-secondary" onClick={() => action.mutate(() => unwrap(api.DELETE("/channels/{channelId}/members/{userId}", { params: { path: { channelId, userId: m.id! } } })))}>
                Remove
              </button>
            ) : (
              <button className="btn-primary" onClick={() => action.mutate(() => unwrap(api.POST("/channels/{channelId}/members", { params: { path: { channelId } }, body: { userId: m.id! } })))}>
                Add
              </button>
            )}
          </li>
        ))}
      </ul>
      <ErrorText error={action.error} />
    </Modal>
  );
}

function ChannelsSection({ members, action }: { members: Member[]; action: ReturnType<typeof useAction> }) {
  const { team } = useTeamContext();
  const teamId = team.id!;
  const [managing, setManaging] = useState<Channel | null>(null);
  const { data: channels = [] } = useQuery({
    queryKey: keys.managedChannels(teamId),
    queryFn: () => unwrap(api.GET("/teams/{teamId}/channels", { params: { path: { teamId }, query: { includePrivate: true } } })).then((r) => r.items ?? []),
  });
  const rename = (channel: Channel) => {
    const name = window.prompt("New channel name", channel.name);
    if (name?.trim()) action.mutate(() => unwrap(api.PATCH("/channels/{channelId}", { params: { path: { channelId: channel.id! } }, body: { name } })));
  };
  return (
    <section className="card">
      <h2 className="section-title mb-3">Channels</h2>
      <ul className="divide-y divide-line">
        {channels.map((channel) => (
          <li key={channel.id} className="flex flex-wrap items-center gap-2 py-2 text-body">
            <span className="flex min-w-0 items-center gap-1 font-medium">
              <ChannelIcon type={channel.type} />
              <span className="truncate">{channel.name}</span>
            </span>
            {channel.isMember === false && <span className="caption">(you are not a member)</span>}
            {!channel.isDefault && (
              <span className="ml-auto flex gap-1">
                {channel.type === "PRIVATE" && (
                  <button className="btn-secondary" onClick={() => setManaging(channel)}>
                    Members
                  </button>
                )}
                <button className="btn-secondary" onClick={() => rename(channel)}>
                  Rename
                </button>
                <button className="btn-danger" onClick={() => window.confirm(`Delete ${channel.name} with all its messages?`) && action.mutate(() => unwrap(api.DELETE("/channels/{channelId}", { params: { path: { channelId: channel.id! } } })))}>
                  Delete
                </button>
              </span>
            )}
          </li>
        ))}
      </ul>
      {managing && <ChannelMembers channel={managing} members={members} action={action} onClose={() => setManaging(null)} />}
    </section>
  );
}

export default function TeamSettingsPage() {
  const { team, isManager, isOwner } = useTeamContext();
  const teamId = team.id!;
  const navigate = useNavigate();
  const action = useAction();
  const { data: members = [] } = useMembers(teamId);
  const [name, setName] = useState(team.name ?? "");
  const [deleting, setDeleting] = useState(false);
  const me = useMe();
  // Spec 4.1: the longest-serving Admin (or Member when there are no Admins) may claim an inactive Owner's team;
  // whether the Owner really was inactive for 30 days is checked by the server (409 OWNER_ACTIVE).
  const claimant = (() => {
    const admins = members.filter((m) => m.role === "ADMIN");
    const pool = admins.length ? admins : members.filter((m) => m.role === "MEMBER");
    return pool.reduce<Member | undefined>((best, m) => (!best || m.joinedAt! < best.joinedAt! ? m : best), undefined);
  })();
  const canClaim = !isOwner && claimant?.id === me.id;

  const leave = () =>
    action.mutate(async () => {
      await unwrap(api.POST("/teams/{teamId}/leave", { params: { path: { teamId } } }));
      navigate("/");
    });

  return (
    <div className="h-full overflow-y-auto">
      <div className="page-narrow flex flex-col gap-4">
        <h1 className="page-title">{isManager ? "Team settings" : "Members"}</h1>
        <ErrorText error={action.error} />
        {isManager && (
          <section className="card">
            <h2 className="section-title mb-3">Team name</h2>
            <div className="flex gap-2">
              <input className="input" value={name} onChange={(e) => setName(e.target.value)} maxLength={64} />
              <button className="btn-primary" onClick={() => action.mutate(() => unwrap(api.PATCH("/teams/{teamId}", { params: { path: { teamId } }, body: { name } })))}>
                Rename
              </button>
            </div>
          </section>
        )}
        <MembersSection members={members} action={action} />
        {isManager && <InvitesSection action={action} />}
        {isManager && <ChannelsSection members={members} action={action} />}
        <section className="card border-danger">
          <h2 className="section-title mb-3 text-danger">Danger zone</h2>
          <div className="flex flex-wrap gap-2">
            {!isOwner && (
              <button className="btn-secondary" onClick={leave}>
                Leave team
              </button>
            )}
            {canClaim && (
              <button className="btn-secondary" onClick={() => action.mutate(() => unwrap(api.POST("/teams/{teamId}/claim-ownership", { params: { path: { teamId } } })))}>
                Claim ownership (Owner inactive 30 days)
              </button>
            )}
            {isOwner && (
              <button className="btn-danger" onClick={() => setDeleting(true)}>
                Delete team
              </button>
            )}
          </div>
          {isOwner && <p className="mt-2 caption">To leave the team, make another Admin the Owner first.</p>}
        </section>
      </div>
      {deleting && (
        <ConfirmByName
          title="Delete team"
          teamName={team.name!}
          action="Delete team and all its data"
          onClose={() => setDeleting(false)}
          onConfirm={() =>
            action.mutate(async () => {
              await unwrap(api.DELETE("/teams/{teamId}", { params: { path: { teamId } } }));
              navigate("/");
            })
          }
        />
      )}
    </div>
  );
}
