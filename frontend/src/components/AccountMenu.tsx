import { useEffect, useRef, useState } from "react";
import { Link, useLocation } from "react-router-dom";
import { useAuth, useMe } from "../hooks/auth";
import { useDismiss } from "../hooks/dismiss";
import { Avatar } from "./ui";

export default function AccountMenu() {
  const me = useMe();
  const { signOut } = useAuth();
  const [open, setOpen] = useState(false);
  const root = useRef<HTMLDivElement>(null);
  const { pathname } = useLocation();
  useDismiss(open, () => setOpen(false), root);
  useEffect(() => setOpen(false), [pathname]);

  return (
    <div ref={root} className="relative shrink-0">
      <button className="flex rounded-control" onClick={() => setOpen(!open)} aria-label="Account menu" aria-expanded={open} title={me.displayName}>
        <Avatar id={me.id} name={me.displayName ?? "?"} />
      </button>
      {open && (
        <div className="popover absolute right-0 top-full z-40 mt-2 w-56 overflow-hidden py-1">
          <div className="border-b border-line px-3 pb-2 pt-1">
            <div className="truncate font-semibold">{me.displayName}</div>
            <div className="truncate caption">@{me.tag}</div>
          </div>
          {/* Inside a team the phone header has no room for these two links. */}
          <Link to="/" className="row md:hidden">
            Your teams
          </Link>
          <Link to="/calendar" className="row md:hidden">
            My calendar
          </Link>
          <Link to="/profile" className="row">
            Profile settings
          </Link>
          <button className="row" onClick={signOut}>
            Log out
          </button>
        </div>
      )}
    </div>
  );
}
