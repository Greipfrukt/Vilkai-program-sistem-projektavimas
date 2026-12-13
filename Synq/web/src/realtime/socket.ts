import { backoffDelay } from './backoff'
import { closeAction, CloseCode, type CloseAction } from './closeCodes'
import { parseServerFrame, type ClientFrame, type ServerFrame } from './frames'

export interface WebSocketLike {
  onmessage: ((event: MessageEvent) => void) | null
  onclose: ((event: CloseEvent) => void) | null
  send(data: string): void
  close(code?: number): void
}

export type SocketStatus = 'idle' | 'connecting' | 'connected' | 'ready' | 'reconnecting' | 'closed'

export type RealtimeSocketOptions = {
  url?: string
  createSocket?: (url: string) => WebSocketLike
  random?: () => number
  onFrame?: (frame: ServerFrame) => void
  onStatus?: (status: SocketStatus) => void
  onClose?: (code: number, action: CloseAction) => void
}

export function defaultSocketUrl(): string {
  const protocol = location.protocol === 'https:' ? 'wss:' : 'ws:'
  return `${protocol}//${location.host}/api/v1/ws`
}

export class RealtimeSocket {
  private readonly options: RealtimeSocketOptions
  private socket: WebSocketLike | null = null
  private workspaceId: string | null = null
  private status: SocketStatus = 'idle'
  private heartbeatTimer: ReturnType<typeof setInterval> | null = null
  private reconnectTimer: ReturnType<typeof setTimeout> | null = null
  private attempt = 0
  private revocationAnnounced = false

  constructor(options: RealtimeSocketOptions = {}) {
    this.options = options
  }

  get currentStatus(): SocketStatus {
    return this.status
  }

  connect(): void {
    this.stopReconnect()
    if (this.socket) {
      return
    }
    const url = this.options.url ?? defaultSocketUrl()
    const create = this.options.createSocket ?? ((u: string) => new WebSocket(u))
    const socket = create(url)
    socket.onmessage = (event) => this.handleMessage(event)
    socket.onclose = (event) => this.handleClose(socket, event.code)
    this.socket = socket
    this.revocationAnnounced = false
    this.setStatus('connecting')
  }

  selectWorkspace(workspaceId: string): void {
    this.workspaceId = workspaceId
    if (this.status === 'connected' || this.status === 'ready') {
      this.setStatus('connected')
      this.send({ type: 'workspace.select', payload: { workspaceId } })
    }
  }

  disconnect(): void {
    this.stopReconnect()
    this.stopHeartbeat()
    this.attempt = 0
    const socket = this.socket
    this.socket = null
    if (socket) {
      socket.onmessage = null
      socket.onclose = null
      socket.close(CloseCode.Normal)
    }
    if (this.status !== 'idle') {
      this.setStatus('closed')
    }
  }

  private send(frame: ClientFrame): void {
    this.socket?.send(JSON.stringify(frame))
  }

  private handleMessage(event: MessageEvent): void {
    if (typeof event.data !== 'string') {
      return
    }
    const frame = parseServerFrame(event.data)
    if (!frame) {
      return
    }
    if (frame.type === 'session.ready') {
      this.attempt = 0
      this.setStatus('connected')
      this.startHeartbeat(frame.payload.heartbeatIntervalSec * 1000)
      if (this.workspaceId) {
        this.send({ type: 'workspace.select', payload: { workspaceId: this.workspaceId } })
      }
    } else if (frame.type === 'workspace.selected' && frame.payload.workspaceId === this.workspaceId) {
      this.setStatus('ready')
    } else if (
      frame.type === 'access.revoked' &&
      frame.payload.scope === 'WORKSPACE' &&
      frame.payload.id === this.workspaceId
    ) {
      this.revocationAnnounced = true
      this.workspaceId = null
    }
    this.options.onFrame?.(frame)
  }

  private handleClose(socket: WebSocketLike, code: number): void {
    if (socket !== this.socket) {
      return
    }
    this.socket = null
    this.stopHeartbeat()
    const alreadyHandled = code === CloseCode.WorkspaceAccessRevoked && this.revocationAnnounced
    const action: CloseAction = alreadyHandled ? { kind: 'reconnect-now' } : closeAction(code)
    const delay = this.reconnectDelay(action)
    if (delay === null) {
      this.setStatus('closed')
    } else {
      this.setStatus('reconnecting')
      this.reconnectTimer = setTimeout(() => this.connect(), delay)
    }
    this.options.onClose?.(code, action)
  }

  private reconnectDelay(action: CloseAction): number | null {
    switch (action.kind) {
      case 'stop':
      case 'sign-in':
        return null
      case 'select-workspace':
        this.workspaceId = null
        return this.nextBackoff(true)
      case 'reconnect-now':
        return this.nextBackoff(true)
      case 'reconnect-after':
        this.attempt += 1
        return action.ms
      case 'backoff':
        return this.nextBackoff(false)
    }
  }

  private nextBackoff(immediateFirst: boolean): number {
    const attempt = this.attempt
    this.attempt += 1
    if (immediateFirst && attempt === 0) {
      return 0
    }
    return backoffDelay(attempt, this.options.random)
  }

  private startHeartbeat(intervalMs: number): void {
    this.stopHeartbeat()
    this.heartbeatTimer = setInterval(() => this.send({ type: 'heartbeat', payload: {} }), intervalMs)
  }

  private stopHeartbeat(): void {
    if (this.heartbeatTimer !== null) {
      clearInterval(this.heartbeatTimer)
      this.heartbeatTimer = null
    }
  }

  private stopReconnect(): void {
    if (this.reconnectTimer !== null) {
      clearTimeout(this.reconnectTimer)
      this.reconnectTimer = null
    }
  }

  private setStatus(status: SocketStatus): void {
    if (status !== this.status) {
      this.status = status
      this.options.onStatus?.(status)
    }
  }
}
