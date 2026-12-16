import { CircleCheck } from "lucide-react";
import { useEffect, useRef, useState, type FormEvent, type ReactNode } from "react";
import { Link, NavLink, useLocation, useNavigate, useSearchParams } from "react-router-dom";
import { ApiError, api, unwrap } from "../api/client";
import { ErrorText, Field, PasswordInput } from "../components/ui";
import { useAuth } from "../hooks/auth";

function AuthCard({ title, tabs = false, children }: { title: string; tabs?: boolean; children: ReactNode }) {
  return (
    <div className="flex min-h-screen items-center justify-center p-4">
      <div className="card w-full max-w-sm">
        <h1 className="mb-1 text-center page-title text-accent">TeamSpace</h1>
        <p className="mb-4 text-center text-body text-muted">Chat, tasks and calendar for your team</p>
        {tabs ? <AuthTabs /> : <h2 className="section-title mb-4">{title}</h2>}
        {children}
      </div>
    </div>
  );
}

/** Log in / Register tabs from wireframe 4.1. */
function AuthTabs() {
  const tab = "nav-item flex-1 justify-center";
  return (
    <div role="tablist" className="mb-4 flex gap-1">
      <NavLink to="/login" role="tab" className={tab} replace>
        Log in
      </NavLink>
      <NavLink to="/register" role="tab" className={tab} replace>
        Register
      </NavLink>
    </div>
  );
}

function ResendButton({ email }: { email: string }) {
  const [state, setState] = useState<"idle" | "sent" | "limited">("idle");
  const resend = async () => {
    try {
      await unwrap(api.POST("/auth/resend-verification", { body: { email } }));
      setState("sent");
    } catch {
      setState("limited");
    }
  };
  return (
    <div className="mt-3 text-body">
      <button type="button" className="btn-secondary" onClick={resend} disabled={!email || state === "sent"}>
        Resend email
      </button>
      {state === "sent" && <p className="mt-2 text-accent">A new link is on its way.</p>}
      {state === "limited" && <p className="error-text mt-2">Too many attempts, try again later.</p>}
    </div>
  );
}

export function LoginPage() {
  const { signIn, user } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (user) navigate((location.state as { from?: string } | null)?.from ?? "/", { replace: true });
  }, [user, navigate, location.state]);

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      signIn(await unwrap(api.POST("/auth/login", { body: { email, password } })));
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  };

  const notVerified = error instanceof ApiError && error.code === "EMAIL_NOT_VERIFIED";
  return (
    <AuthCard title="Log in" tabs>
      <form onSubmit={submit}>
        <Field label="Email">
          <input className="input" type="email" value={email} onChange={(e) => setEmail(e.target.value)} required autoFocus />
        </Field>
        <Field label="Password">
          <PasswordInput value={password} onChange={(e) => setPassword(e.target.value)} required />
        </Field>
        <button className="btn-primary w-full" disabled={busy}>
          Log in
        </button>
        <ErrorText error={error} />
        {notVerified && <ResendButton email={email} />}
      </form>
      <p className="mt-4 text-body text-muted">
        No account? <Link className="link" to="/register">Register</Link>
      </p>
    </AuthCard>
  );
}

export function RegisterPage() {
  const navigate = useNavigate();
  const [form, setForm] = useState({ email: "", tag: "", displayName: "", password: "" });
  const [tagFree, setTagFree] = useState<boolean | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const timer = useRef<number | undefined>(undefined);

  useEffect(() => {
    window.clearTimeout(timer.current);
    setTagFree(null);
    if (form.tag.length < 3) return;
    timer.current = window.setTimeout(async () => {
      const result = await api.GET("/users/tag-available", { params: { query: { tag: form.tag } } });
      setTagFree(result.data?.available ?? false);
    }, 400);
  }, [form.tag]);

  const update = (key: keyof typeof form) => (e: { target: { value: string } }) => setForm({ ...form, [key]: e.target.value });

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await unwrap(
        api.POST("/auth/register", {
          body: { email: form.email, tag: form.tag, password: form.password, displayName: form.displayName || undefined },
        }),
      );
      navigate("/check-email", { state: { email: form.email } });
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  };

  return (
    <AuthCard title="Create an account" tabs>
      <form onSubmit={submit}>
        <Field label="Email">
          <input className="input" type="email" value={form.email} onChange={update("email")} required maxLength={254} />
        </Field>
        <Field label="Tag (used for @mentions, cannot be changed)">
          <input className="input" value={form.tag} onChange={(e) => setForm({ ...form, tag: e.target.value.toLowerCase() })} required minLength={3} maxLength={32} pattern="[a-z0-9_.]+" />
          {tagFree === true && <span className="text-body text-accent">@{form.tag} is available</span>}
          {tagFree === false && <span className="error-text">@{form.tag} is not available</span>}
        </Field>
        <Field label="Display name (optional)">
          <input className="input" value={form.displayName} onChange={update("displayName")} maxLength={32} />
        </Field>
        <Field label="Password (8-128 characters)">
          <PasswordInput value={form.password} onChange={update("password")} required minLength={8} maxLength={128} />
        </Field>
        <button className="btn-primary w-full" disabled={busy}>
          Register
        </button>
        <ErrorText error={error} />
      </form>
      <p className="mt-4 text-body text-muted">
        Have an account? <Link className="link" to="/login">Log in</Link>
      </p>
    </AuthCard>
  );
}

export function CheckEmailPage() {
  const email = (useLocation().state as { email?: string } | null)?.email ?? "";
  return (
    <AuthCard title="Check your email">
      <p className="text-body text-muted">
        We sent a confirmation link to <strong>{email || "your email"}</strong>. It is valid for 24 hours.
      </p>
      <ResendButton email={email} />
      <p className="mt-4 text-body">
        <Link className="link" to="/login">Back to login</Link>
      </p>
    </AuthCard>
  );
}

export function VerifyEmailPage() {
  const [params] = useSearchParams();
  const { signIn } = useAuth();
  const navigate = useNavigate();
  const [error, setError] = useState<unknown>(null);
  const [email, setEmail] = useState("");
  const [confirmed, setConfirmed] = useState(false);
  const started = useRef(false);

  useEffect(() => {
    if (started.current) return;
    started.current = true;
    unwrap(api.POST("/auth/verify-email", { body: { token: params.get("token") ?? "" } }))
      .then((result) => {
        signIn(result);
        setConfirmed(true);
      })
      .catch(setError);
  }, [params, signIn, navigate]);

  const expired = error instanceof ApiError && error.code === "VERIFICATION_TOKEN_EXPIRED";
  if (confirmed) {
    return (
      <AuthCard title="Email confirmed">
        <CircleCheck size={48} className="mx-auto mb-4 text-accent" />
        <p className="mb-4 text-center text-body text-muted">Your account is active and you are logged in.</p>
        <button className="btn-primary w-full" onClick={() => navigate("/", { replace: true })} autoFocus>
          Continue
        </button>
      </AuthCard>
    );
  }
  return (
    <AuthCard title="Confirming your email">
      {!error && <p className="text-body text-muted">One moment…</p>}
      <ErrorText error={error} />
      {expired && (
        <div className="mt-3">
          <Field label="Email to send a new link to">
            <input className="input" type="email" value={email} onChange={(e) => setEmail(e.target.value)} />
          </Field>
          <ResendButton email={email} />
        </div>
      )}
      {Boolean(error) && (
        <Link className="mt-4 inline-block text-body link" to="/login">
          Go to login
        </Link>
      )}
    </AuthCard>
  );
}
