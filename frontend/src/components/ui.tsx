import { Hash, Lock, X } from "lucide-react";
import { useState, type InputHTMLAttributes, type ReactNode } from "react";
import { Link } from "react-router-dom";
import { ApiError, errorMessage, type TaskStatus } from "../api/client";
import { initials, STATUS_LABELS } from "../lib/format";

export function CloseButton({ label = "Close", className = "", onClick }: { label?: string; className?: string; onClick: () => void }) {
  return (
    <button type="button" className={`btn-ghost btn-icon shrink-0 ${className}`} onClick={onClick} aria-label={label}>
      <X size={16} />
    </button>
  );
}

export function Modal({ title, onClose, children }: { title: string; onClose: () => void; children: ReactNode }) {
  return (
    <div className="fixed inset-0 z-40 flex items-center justify-center bg-black/40 p-4" onClick={onClose}>
      <div className="max-h-full w-full max-w-lg overflow-y-auto popover p-4 sm:p-6" onClick={(e) => e.stopPropagation()} role="dialog" aria-label={title}>
        <div className="mb-4 flex items-center justify-between">
          <h2 className="section-title">{title}</h2>
          <CloseButton onClick={onClose} />
        </div>
        {children}
      </div>
    </div>
  );
}

/** Scrolling content area, for pages outside the team workspace. */
export function ContentPanel({ children }: { children: ReactNode }) {
  return <div className="h-full overflow-y-auto">{children}</div>;
}

export function ErrorText({ error }: { error: unknown }) {
  if (!error) return null;
  return <p className="error-text mt-2">{errorMessage(error)}</p>;
}

const AVATAR_COLORS = 8;

/** The colour comes from the user id, so a person looks the same everywhere. */
export function Avatar({ id, name }: { id?: number; name: string }) {
  return (
    <span
      aria-hidden="true"
      className="inline-flex h-8 w-8 shrink-0 items-center justify-center rounded-control text-caption font-semibold text-white"
      style={{ backgroundColor: `var(--avatar-${(id ?? 0) % AVATAR_COLORS})` }}
    >
      {initials(name)}
    </span>
  );
}

export function RoleBadge({ role }: { role: string }) {
  const colors: Record<string, string> = { OWNER: "bg-accent text-on-accent", ADMIN: "bg-accent-soft text-accent-strong", MEMBER: "border-line-strong text-muted" };
  return <span className={`badge ${colors[role] ?? colors.MEMBER}`}>{role.charAt(0) + role.slice(1).toLowerCase()}</span>;
}

/** Task status colours get darker as the work progresses. */
export const STATUS_STYLES: Record<TaskStatus, string> = {
  OPEN: "border-line-strong bg-surface text-muted",
  IN_PROGRESS: "border-transparent bg-blue-50 text-blue-900",
  PENDING_REVIEW: "border-transparent bg-blue-200 text-blue-900",
  DONE: "border-transparent bg-accent text-on-accent",
};

export function StatusBadge({ status }: { status: TaskStatus }) {
  return <span className={`inline-flex rounded-full border px-2 text-caption font-medium ${STATUS_STYLES[status]}`}>{STATUS_LABELS[status]}</span>;
}

export function ChannelIcon({ type }: { type?: string }) {
  return type === "PRIVATE" ? <Lock size={16} className="shrink-0" aria-label="Private" /> : <Hash size={16} className="shrink-0" />;
}

/** Loading and empty-list text. */
export function Hint({ className = "", children = "Loading…" }: { className?: string; children?: ReactNode }) {
  return <p className={`text-body text-muted ${className}`}>{children}</p>;
}

export function InviteCode({ code }: { code: string }) {
  return <code className="rounded-control border border-line px-3 py-1 text-center text-section font-semibold tracking-widest">{code.replace(/^(.{4})(?=[^-])/, "$1-")}</code>;
}

export function CopyButton({ text }: { text: string }) {
  const [copied, setCopied] = useState(false);
  const copy = async () => {
    try {
      await navigator.clipboard.writeText(text);
      setCopied(true);
    } catch {
      setCopied(false);
    }
  };
  return (
    <button type="button" className="btn-secondary" onClick={copy}>
      {copied ? "Copied" : "Copy"}
    </button>
  );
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
        className="btn-ghost btn-sm absolute inset-y-0 right-2 my-auto h-7"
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
      <div className="text-display font-bold text-accent">{content.code}</div>
      <h1 className="page-title">{title ?? content.title}</h1>
      <p className="max-w-sm text-body text-muted">{content.text}</p>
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
