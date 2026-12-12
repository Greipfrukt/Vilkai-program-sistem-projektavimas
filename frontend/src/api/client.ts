import createClient, { type Middleware } from "openapi-fetch";
import type { components, paths } from "./schema";

type S = components["schemas"];
export type UserRef = S["UserRef"];
export type Me = S["Me"];
export type Role = S["Role"];
export type Team = S["Team"];
export type TeamListItem = S["TeamListItem"];
export type Member = S["Member"];
export type Invite = S["Invite"];
export type Task = S["Task"];
export type TaskStatus = S["TaskStatus"];
export type Channel = S["Channel"];
export type Message = S["Message"];
export type ReactionSummary = S["ReactionSummary"];
export type PinListItem = S["PinListItem"];
export type NotificationItem = S["NotificationItem"];
export type UnreadChannel = S["UnreadChannel"];
export type SearchResult = S["SearchResult"];
export type Availability = S["Availability"];
export type AuthTokens = S["AuthTokens"];

export class ApiError extends Error {
  constructor(
    public status: number,
    public code: string,
    message: string,
    public body: Record<string, unknown> = {},
    public retryAfter?: number,
  ) {
    super(message);
  }
}

/**
 * Where the API lives. Defaults to "/api/v1" on the same origin (nginx in Docker, the Vite proxy in development).
 * Set VITE_API_BASE_URL at build time, e.g. "https://api.example.com/api/v1", to use another origin; that origin
 * must then allow this one in the backend's CORS_ORIGINS.
 */
export const API_BASE = (import.meta.env.VITE_API_BASE_URL || "/api/v1").replace(/\/+$/, "");

/** WebSocket URL of the same API (spec 7.1: {API_BASE}/ws). */
export function websocketUrl(): string {
  const base = new URL(API_BASE, window.location.href);
  base.protocol = base.protocol === "https:" ? "wss:" : "ws:";
  return `${base.href.replace(/\/+$/, "")}/ws`;
}

type Listener = (token: string | null) => void;
let accessToken: string | null = null;
const listeners = new Set<Listener>();

export const session = {
  get token() {
    return accessToken;
  },
  set(token: string | null) {
    accessToken = token;
    listeners.forEach((listener) => listener(token));
  },
  subscribe(listener: Listener) {
    listeners.add(listener);
    return () => {
      listeners.delete(listener);
    };
  },
};

export function tokenExpiresWithin(token: string, seconds: number): boolean {
  try {
    const payload = token.split(".")[1].replace(/-/g, "+").replace(/_/g, "/");
    const { exp } = JSON.parse(atob(payload)) as { exp?: number };
    return typeof exp === "number" && exp * 1000 - Date.now() < seconds * 1000;
  } catch {
    return true;
  }
}

let refreshing: Promise<string | null> | null = null;

function postRefresh(): Promise<Response> {
  return fetch(`${API_BASE}/auth/refresh`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: "{}",
    credentials: "include",
  });
}

async function refreshOnce(): Promise<string | null> {
  let response = await postRefresh();
  // Another tab may have rotated the cookie a moment ago; the server rejects the old token without
  // revoking the session, and the browser already holds the new cookie, so one retry is enough.
  if (response.status === 401) response = await postRefresh();
  if (response.ok) {
    const token = ((await response.json()) as AuthTokens).accessToken ?? null;
    session.set(token);
    return token;
  }
  if ([400, 401, 403].includes(response.status)) session.set(null);
  return null;
}

/**
 * One refresh at a time per tab, and across tabs where the Web Locks API exists: all tabs share the
 * refresh cookie, and two tabs rotating it at the same moment would otherwise race.
 */
export function refreshAccessToken(): Promise<string | null> {
  if (!refreshing) {
    const run = (): Promise<string | null> => refreshOnce().catch(() => null);
    const locked = navigator.locks
      ? new Promise<string | null>((resolve) => {
          // The lock is held until run() settles, so other tabs wait and then reuse the rotated cookie.
          void navigator.locks.request("teamspace-refresh", () => run().then(resolve)).catch(() => resolve(null));
        })
      : run();
    refreshing = locked.finally(() => {
      refreshing = null;
    });
  }
  return refreshing;
}

const pending = new Map<string, Request>();

const authMiddleware: Middleware = {
  onRequest({ request, id }) {
    if (accessToken) request.headers.set("Authorization", `Bearer ${accessToken}`);
    pending.set(id, request.clone());
    return request;
  },
  async onResponse({ response, id }) {
    const original = pending.get(id);
    pending.delete(id);
    if (response.status !== 401 || !original || original.url.includes("/auth/")) return response;
    const body = await response.clone().json().catch(() => ({}));
    if (body?.error?.code !== "TOKEN_EXPIRED") return response;
    const token = await refreshAccessToken();
    if (!token) return response;
    original.headers.set("Authorization", `Bearer ${token}`);
    return fetch(original);
  },
};

export const api = createClient<paths>({ baseUrl: API_BASE, credentials: "include" });
api.use(authMiddleware);

type Result<T> = { data?: T; error?: unknown; response: Response };

export async function unwrap<T>(promise: Promise<Result<T>>): Promise<T> {
  const { data, error, response } = await promise;
  if (error !== undefined || !response.ok) {
    const body = (error as { error?: { code?: string; message?: string } & Record<string, unknown> })?.error ?? {};
    throw new ApiError(response.status, body.code ?? "INTERNAL_ERROR", body.message ?? response.statusText, body, Number(response.headers.get("Retry-After")) || undefined);
  }
  return data as T;
}

export function errorMessage(error: unknown): string {
  if (error instanceof ApiError) {
    const details = (error.body.details as { field: string; issue: string }[] | null) ?? [];
    return details.length ? details.map((d) => `${d.field}: ${d.issue}`).join(", ") : error.message;
  }
  return "Something went wrong.";
}
