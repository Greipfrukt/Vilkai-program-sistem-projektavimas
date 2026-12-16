import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useState, type FormEvent } from "react";
import { Link, useLocation, useNavigate } from "react-router-dom";
import { ApiError, api, unwrap } from "../api/client";
import { ErrorPage, ErrorText, Hint, RoleBadge } from "../components/ui";
import { keys, useTeams } from "../hooks/queries";

export default function TeamsPage() {
  const { data: teams = [], isLoading, error, refetch } = useTeams();
  const client = useQueryClient();
  const navigate = useNavigate();
  const [name, setName] = useState("");
  const [code, setCode] = useState("");
  const notice = (useLocation().state as { notice?: string } | null)?.notice;

  const create = useMutation({
    mutationFn: () => unwrap(api.POST("/teams", { body: { name } })),
    onSuccess: (team) => {
      client.invalidateQueries({ queryKey: keys.teams });
      navigate(`/teams/${team.id}/channels/${team.generalChannelId}`);
    },
  });

  const join = useMutation({
    mutationFn: () => unwrap(api.POST("/invites/join", { body: { code } })),
    onSuccess: (result) => {
      client.invalidateQueries({ queryKey: keys.teams });
      navigate(`/teams/${result.team?.id}/channels/${result.team?.generalChannelId}`);
    },
    onError: (error) => {
      if (error instanceof ApiError && error.code === "ALREADY_MEMBER") navigate(`/teams/${error.body.teamId}`);
    },
  });

  const submit = (mutation: { mutate: () => void }) => (event: FormEvent) => {
    event.preventDefault();
    mutation.mutate();
  };

  if (error) return <ErrorPage kind="server" onRetry={() => void refetch()} />;

  return (
    <div className="page-narrow">
      {notice && <div className="notice mb-4">{notice}</div>}
      <h1 className="page-title mb-4">Your teams</h1>
      {isLoading && <Hint />}
      {!isLoading && teams.length === 0 && <Hint className="mb-4">You are not in a team yet. Create one or join with an invite code.</Hint>}
      <ul className="mb-8 grid gap-4 sm:grid-cols-2">
        {teams.map((team) => (
          <li key={team.id}>
            <Link to={`/teams/${team.id}`} className="card block hover:border-accent">
              <div className="flex items-center justify-between gap-2">
                <span className="font-semibold">{team.name}</span>
                <RoleBadge role={team.myRole ?? "MEMBER"} />
              </div>
              <span className="text-body text-muted">{team.memberCount} members</span>
            </Link>
          </li>
        ))}
      </ul>
      <div className="grid gap-4 sm:grid-cols-2">
        <form className="card" onSubmit={submit(create)}>
          <h2 className="section-title mb-3">Create team</h2>
          <input className="input mb-3" placeholder="Team name" value={name} onChange={(e) => setName(e.target.value)} maxLength={64} required />
          <button className="btn-primary" disabled={create.isPending}>
            Create team
          </button>
          <ErrorText error={create.error} />
        </form>
        <form className="card" onSubmit={submit(join)}>
          <h2 className="section-title mb-3">Join team</h2>
          <input className="input mb-3 uppercase" placeholder="K7Q2-M9XA" value={code} onChange={(e) => setCode(e.target.value)} required />
          <button className="btn-primary" disabled={join.isPending}>
            Join team
          </button>
          <ErrorText error={join.error} />
        </form>
      </div>
    </div>
  );
}
