import { Menu } from "lucide-react";
import { useEffect, useState } from "react";
import { NavLink, Outlet, useLocation, useMatch } from "react-router-dom";
import { useUnread } from "../hooks/queries";
import type { ShellContext } from "../hooks/team";
import { noticeStore, useNotice } from "../realtime/notice";
import { useRealtime } from "../realtime/useRealtime";
import AccountMenu from "./AccountMenu";
import SearchBox from "./SearchBox";
import TeamRail from "./TeamRail";
import { CloseButton } from "./ui";

function OpenNavigation({ teamId, onClick }: { teamId: number; onClick: () => void }) {
  const { data: unread = [] } = useUnread(teamId);
  return (
    <button className="btn-ghost btn-icon relative shrink-0 md:hidden" onClick={onClick} aria-label="Open navigation">
      <Menu size={20} />
      {unread.some((u) => u.unreadCount) && <span className="absolute right-0 top-0 h-2 w-2 rounded-full bg-accent" />}
    </button>
  );
}

export default function AppShell() {
  const notice = useNotice();
  const { pathname } = useLocation();
  const teamId = Number(useMatch("/teams/:teamId/*")?.params.teamId) || undefined;
  const [navOpen, setNavOpen] = useState(false);
  useRealtime();

  // On phones the team sidebar is a drawer; close it whenever the user goes somewhere.
  useEffect(() => setNavOpen(false), [pathname]);

  const context: ShellContext = { navOpen, closeNav: () => setNavOpen(false) };
  return (
    <div className="flex h-screen flex-col bg-surface">
      <header className="frame flex h-12 shrink-0 items-center gap-2 bg-blue-950 px-2 text-ink sm:px-4 md:grid md:grid-cols-[1fr_minmax(0,36rem)_1fr] md:gap-4">
        <div className="flex shrink-0 items-center gap-4">
          {teamId && <OpenNavigation teamId={teamId} onClick={() => setNavOpen(true)} />}
          <NavLink to="/" className={`section-title ${teamId ? "hidden lg:inline" : "hidden sm:inline"}`}>
            TeamSpace
          </NavLink>
          <nav className={`gap-1 whitespace-nowrap ${teamId ? "hidden md:flex" : "flex"}`}>
            <NavLink to="/" end className="nav-item">
              Teams
            </NavLink>
            <NavLink to="/calendar" className="nav-item">
              My calendar
            </NavLink>
          </nav>
        </div>
        <div className="min-w-0 flex-1">{teamId && <SearchBox key={teamId} teamId={teamId} />}</div>
        <div className="flex justify-end">
          <AccountMenu />
        </div>
      </header>
      {notice && (
        <div role="status" className="flex items-center justify-between gap-2 bg-accent-soft px-4 py-2 text-accent-strong">
          <span>{notice}</span>
          <CloseButton label="Dismiss" onClick={noticeStore.clear} />
        </div>
      )}
      <div className="flex min-h-0 flex-1">
        <TeamRail currentId={teamId} className="hidden md:flex" />
        <main className="min-w-0 flex-1">
          <Outlet context={context} />
        </main>
      </div>
    </div>
  );
}
