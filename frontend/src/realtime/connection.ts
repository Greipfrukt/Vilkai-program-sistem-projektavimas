import { refreshAccessToken, session, tokenExpiresWithin, websocketUrl } from "../api/client";

export type ServerEvent = { event: string; occurredAt: string; data: Record<string, any> };
type Handler = (event: ServerEvent) => void;

const BACKOFF = [1000, 2000, 5000, 10000, 30000];
/** Spec 7.1 Heartbeat: a connection silent for 30 s is lost. The server sends connection.heartbeat every 15 s. */
const SILENCE_LIMIT = 30_000;

export class RealtimeConnection {
  private socket: WebSocket | null = null;
  private attempt = 0;
  private stopped = true;
  private retryTimer: number | undefined;
  private silenceTimer: number | undefined;
  private handlers = new Set<Handler>();

  start() {
    if (!this.stopped) return;
    this.stopped = false;
    this.open();
  }

  stop() {
    this.stopped = true;
    window.clearTimeout(this.retryTimer);
    window.clearTimeout(this.silenceTimer);
    this.socket?.close(1000);
    this.socket = null;
  }

  subscribe(handler: Handler) {
    this.handlers.add(handler);
    return () => {
      this.handlers.delete(handler);
    };
  }

  send(action: string, data: Record<string, unknown>) {
    if (this.socket?.readyState === WebSocket.OPEN) this.socket.send(JSON.stringify({ action, data }));
  }

  private open() {
    const token = session.token;
    if (!token || this.stopped) return;
    const socket = new WebSocket(`${websocketUrl()}?access_token=${encodeURIComponent(token)}`);
    this.socket = socket;
    this.watchSilence(socket);
    socket.onmessage = (message) => {
      this.watchSilence(socket);
      const event = JSON.parse(message.data) as ServerEvent;
      if (event.event === "connection.ready") this.attempt = 0;
      this.handlers.forEach((handler) => handler(event));
    };
    socket.onclose = async (close) => {
      if (this.stopped || this.socket !== socket) return;
      window.clearTimeout(this.silenceTimer);
      // Spec 7.2: 1000 is a normal closure, after which the client does nothing.
      if (close.code === 1000) return;
      // A handshake rejected with HTTP 401 (expired token) also surfaces as 1006, so refresh then only if the token is stale.
      const expired = close.code === 1006 && !!session.token && tokenExpiresWithin(session.token, 30);
      if (close.code === 4401 || expired) await refreshAccessToken();
      if (this.stopped || this.socket !== socket) return;
      this.scheduleReconnect();
    };
  }

  /** Restarts the 30 s timer; when it runs out the connection is treated as lost even if the browser has not noticed. */
  private watchSilence(socket: WebSocket) {
    window.clearTimeout(this.silenceTimer);
    this.silenceTimer = window.setTimeout(() => {
      if (this.stopped || this.socket !== socket) return;
      // A dead connection may take minutes to report its close, so let it go and reconnect now.
      this.socket = null;
      socket.onclose = null;
      socket.onmessage = null;
      socket.close(4000, "No frames for 30 s");
      this.scheduleReconnect();
    }, SILENCE_LIMIT);
  }

  private scheduleReconnect() {
    const base = BACKOFF[Math.min(this.attempt, BACKOFF.length - 1)];
    this.attempt += 1;
    const jitter = base * 0.2 * Math.random();
    this.retryTimer = window.setTimeout(() => this.open(), base + jitter);
  }
}

export const realtime = new RealtimeConnection();
