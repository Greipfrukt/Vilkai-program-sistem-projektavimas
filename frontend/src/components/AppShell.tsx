import { NavLink, Outlet } from "react-router-dom";
import { useAuth, useMe } from "../hooks/auth";
import { noticeStore, useNotice } from "../realtime/notice";
import { useRealtime } from "../realtime/useRealtime";

export default function AppShell() {
  const me = useMe();
  const { signOut } = useAuth();
  const notice = useNotice();
  useRealtime();
  return (
    <div className="flex h-screen flex-col">
      <header className="flex items-center gap-2 border-b border-slate-200 bg-white px-2 py-2 sm:gap-4 sm:px-4">
        <NavLink to="/" className="hidden text-lg font-bold text-indigo-700 sm:inline">
          TeamSpace
        </NavLink>
        <nav className="flex shrink-0 gap-1 whitespace-nowrap text-sm">
          <NavLink to="/" end className={({ isActive }) => `btn-ghost ${isActive ? "bg-slate-200" : ""}`}>
            Teams
          </NavLink>
          <NavLink to="/calendar" className={({ isActive }) => `btn-ghost ${isActive ? "bg-slate-200" : ""}`}>
            My calendar
          </NavLink>
        </nav>
        <div className="ml-auto flex min-w-0 items-center gap-2 text-sm">
          <NavLink to="/profile" className="btn-ghost min-w-0 truncate" title="Profile settings">
            {me.displayName} <span className="hidden text-slate-400 sm:inline">@{me.tag}</span>
          </NavLink>
          <button className="btn-secondary shrink-0" onClick={signOut}>
            Log out
          </button>
        </div>
      </header>
      {notice && (
        <div role="status" className="flex items-center justify-between gap-2 bg-amber-100 px-4 py-2 text-sm text-amber-900">
          <span>{notice}</span>
          <button className="btn-ghost" onClick={noticeStore.clear} aria-label="Dismiss">
            ✕
          </button>
        </div>
      )}
      <main className="min-h-0 flex-1">
        <Outlet />
      </main>
    </div>
  );
}
