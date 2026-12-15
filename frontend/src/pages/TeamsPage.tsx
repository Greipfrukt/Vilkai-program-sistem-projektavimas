import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useState, type FormEvent } from "react";
import { Link, useLocation, useNavigate } from "react-router-dom";
import { ApiError, api, unwrap } from "../api/client";
import { ErrorPage, ErrorText, RoleBadge } from "../components/ui";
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
    <div className="mx-auto max-w-3xl p-4 sm:p-6">
      {notice && <div className="mb-4 rounded-md bg-amber-100 px-4 py-2 text-sm text-amber-900">{notice}</div>}
      <h1 className="mb-4 text-2xl font-bold">Your teams</h1>
      {isLoading && <p className="text-slate-500">Loading…</p>}
      {!isLoading && teams.length === 0 && <p className="mb-4 text-slate-600">You are not in a team yet. Create one or join with an invite code.</p>}
      <ul className="mb-8 grid gap-3 sm:grid-cols-2">
        {teams.map((team) => (
          <li key={team.id}>
            <Link to={`/teams/${team.id}`} className="card block hover:border-indigo-300">
              <div className="flex items-center justify-between">
                <span className="font-semibold">{team.name}</span>
                <RoleBadge role={team.myRole ?? "MEMBER"} />
              </div>
              <span className="text-sm text-slate-500">{team.memberCount} members</span>
            </Link>
          </li>
        ))}
      </ul>
      <div className="grid gap-4 sm:grid-cols-2">
        <form className="card" onSubmit={submit(create)}>
          <h2 className="mb-2 font-semibold">Create team</h2>
          <input className="input mb-2" placeholder="Team name" value={name} onChange={(e) => setName(e.target.value)} maxLength={64} required />
          <button className="btn-primary" disabled={create.isPending}>
            Create team
          </button>
          <ErrorText error={create.error} />
        </form>
        <form className="card" onSubmit={submit(join)}>
          <h2 className="mb-2 font-semibold">Join team</h2>
          <input className="input mb-2 uppercase" placeholder="K7Q2-M9XA" value={code} onChange={(e) => setCode(e.target.value)} required />
          <button className="btn-primary" disabled={join.isPending}>
            Join team
          </button>
          <ErrorText error={join.error} />
        </form>
      </div>
    </div>
  );
}
