import { useState, type InputHTMLAttributes, type ReactNode } from "react";
import { Link } from "react-router-dom";
import { ApiError, errorMessage } from "../api/client";

export function Modal({ title, onClose, children }: { title: string; onClose: () => void; children: ReactNode }) {
  return (
    <div className="fixed inset-0 z-40 flex items-center justify-center bg-slate-900/40 p-4" onClick={onClose}>
      <div className="max-h-full w-full max-w-lg overflow-y-auto rounded-lg bg-white p-5 shadow-xl" onClick={(e) => e.stopPropagation()} role="dialog" aria-label={title}>
        <div className="mb-4 flex items-center justify-between">
          <h2 className="text-lg font-semibold">{title}</h2>
          <button className="btn-ghost" onClick={onClose} aria-label="Close">
            ✕
          </button>
        </div>
        {children}
      </div>
    </div>
  );
}

export function ErrorText({ error }: { error: unknown }) {
  if (!error) return null;
  return <p className="mt-2 text-sm text-red-600">{errorMessage(error)}</p>;
}

export function Avatar({ name, online }: { name: string; online?: boolean }) {
  const initials = name.trim().slice(0, 2).toUpperCase();
  return (
    <span className="relative inline-flex h-8 w-8 shrink-0 items-center justify-center rounded-full bg-indigo-100 text-xs font-semibold text-indigo-700">
      {initials}
      {online !== undefined && (
        <span className={`absolute -bottom-0.5 -right-0.5 h-3 w-3 rounded-full border-2 border-white ${online ? "bg-emerald-500" : "bg-slate-300"}`} />
      )}
    </span>
  );
}

export function RoleBadge({ role }: { role: string }) {
  const colors: Record<string, string> = { OWNER: "bg-amber-100 text-amber-800", ADMIN: "bg-sky-100 text-sky-800", MEMBER: "bg-slate-100 text-slate-700" };
  return <span className={`rounded px-1.5 py-0.5 text-xs font-medium ${colors[role] ?? colors.MEMBER}`}>{role.toLowerCase()}</span>;
}

export function Field({ label, children }: { label: string; children: ReactNode }) {
  return (
    <label className="mb-3 block">
      <span className="label">{label}</span>
      {children}
    </label>
  );
}

/** Password field with the Show / Hide toggle from wireframe 4.1. */
export function PasswordInput(props: Omit<InputHTMLAttributes<HTMLInputElement>, "type">) {
  const [visible, setVisible] = useState(false);
  return (
    <span className="relative block">
      <input {...props} className="input pr-16" type={visible ? "text" : "password"} />
      <button
        type="button"
        className="absolute inset-y-0 right-2 my-auto h-7 rounded px-2 text-xs text-slate-500 hover:bg-slate-100"
        onClick={(event) => {
          event.preventDefault();
          setVisible(!visible);
        }}
        aria-pressed={visible}
      >
        {visible ? "Hide" : "Show"}
      </button>
    </span>
  );
}

type ErrorKind = "not-found" | "no-access" | "server";

const ERROR_TEXT: Record<ErrorKind, { code: string; title: string; text: string }> = {
  "not-found": { code: "404", title: "Page not found", text: "This page does not exist or was moved." },
  "no-access": { code: "403", title: "No access", text: "You are not a member of this team, or it no longer exists." },
  server: { code: "500", title: "Something went wrong", text: "Check your connection and try again." },
};

/** Error kind for a failed request: 403/404 means the resource is not visible, anything else is a server or network problem. */
export function errorKind(error: unknown): ErrorKind {
  return error instanceof ApiError && (error.status === 403 || error.status === 404) ? "no-access" : "server";
}

/** Custom HTTP error pages from wireframe 4.10. */
export function ErrorPage({ kind, title, onRetry }: { kind: ErrorKind; title?: string; onRetry?: () => void }) {
  const content = ERROR_TEXT[kind];
  return (
    <div className="flex h-full min-h-[60vh] flex-col items-center justify-center gap-3 p-6 text-center">
      <div className="text-6xl font-bold text-slate-300">{content.code}</div>
      <h1 className="text-xl font-semibold">{title ?? content.title}</h1>
      <p className="max-w-sm text-sm text-slate-500">{content.text}</p>
      <div className="mt-2 flex flex-col gap-2 sm:flex-row">
        {onRetry && (
          <button className="btn-primary" onClick={onRetry}>
            Retry
          </button>
        )}
        <Link to="/" className={onRetry ? "btn-secondary" : "btn-primary"}>
          Back to team list
        </Link>
      </div>
    </div>
  );
}
