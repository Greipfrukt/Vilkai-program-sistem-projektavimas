import { refreshAccessToken, session, tokenExpiresWithin, websocketUrl } from "../api/client";

export type ServerEvent = { event: string; occurredAt: string; data: Record<string, any> };
type Handler = (event: ServerEvent) => void;

const BACKOFF = [1000, 2000, 5000, 10000, 30000];

export class RealtimeConnection {
  private socket: WebSocket | null = null;
  private attempt = 0;
  private stopped = true;
  private retryTimer: number | undefined;
  private handlers = new Set<Handler>();

  start() {
    if (!this.stopped) return;
    this.stopped = false;
    this.open();
  }

  stop() {
    this.stopped = true;
    window.clearTimeout(this.retryTimer);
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
    socket.onmessage = (message) => {
      const event = JSON.parse(message.data) as ServerEvent;
      if (event.event === "connection.ready") this.attempt = 0;
      this.handlers.forEach((handler) => handler(event));
    };
    socket.onclose = async (close) => {
      if (this.stopped || this.socket !== socket) return;
      // A handshake rejected with HTTP 401 (expired token) also surfaces as 1006, so refresh then only if the token is stale.
      const expired = close.code === 1006 && !!session.token && tokenExpiresWithin(session.token, 30);
      if (close.code === 4401 || expired) await refreshAccessToken();
      if (this.stopped || this.socket !== socket) return;
      this.scheduleReconnect();
    };
  }

  private scheduleReconnect() {
    const base = BACKOFF[Math.min(this.attempt, BACKOFF.length - 1)];
    this.attempt += 1;
    const jitter = base * 0.2 * Math.random();
    this.retryTimer = window.setTimeout(() => this.open(), base + jitter);
  }
}

export const realtime = new RealtimeConnection();
