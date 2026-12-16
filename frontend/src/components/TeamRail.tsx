import { Plus } from "lucide-react";
import { Link } from "react-router-dom";
import { useTeams } from "../hooks/queries";
import { initials } from "../lib/format";

/** Team switcher (wireframe 4.3). Part of the page frame, so it is there on every signed-in page. */
export default function TeamRail({ currentId, className = "" }: { currentId?: number; className?: string }) {
  const { data: teams = [] } = useTeams();
  return (
    <nav aria-label="Teams" className={`frame square-buttons w-14 shrink-0 flex-col items-center gap-2 overflow-y-auto bg-blue-950 py-2 ${className}`}>
      {teams.map((team) => (
        <Link
          key={team.id}
          to={`/teams/${team.id}`}
          title={team.name}
          aria-label={team.name}
          aria-current={team.id === currentId ? "page" : undefined}
          className={`flex h-9 w-9 shrink-0 items-center justify-center rounded-control text-body font-semibold transition-colors ${
            team.id === currentId ? "bg-blue-50 text-blue-900" : "bg-white/10 text-ink hover:bg-white/20"
          }`}
        >
          {initials(team.name ?? "")}
        </Link>
      ))}
      <Link to="/" title="Create or join a team" aria-label="Create or join a team" className="btn-ghost btn-icon h-9 w-9 shrink-0">
        <Plus size={18} />
      </Link>
    </nav>
  );
}
