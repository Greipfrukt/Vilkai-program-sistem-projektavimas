import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { ServerFrame } from './frames'
import { RealtimeSocket, type SocketStatus, type WebSocketLike } from './socket'

const WS = 'workspace-1'
const OTHER_WS = 'workspace-2'

class FakeSocket implements WebSocketLike {
  onmessage: ((event: MessageEvent) => void) | null = null
  onclose: ((event: CloseEvent) => void) | null = null
  readonly sent: unknown[] = []
  closedWith: number | undefined
  readonly url: string

  constructor(url: string) {
    this.url = url
  }

  send(data: string): void {
    this.sent.push(JSON.parse(data))
  }

  close(code?: number): void {
    this.closedWith = code
  }

  receive(frame: unknown): void {
    this.onmessage?.({ data: typeof frame === 'string' ? frame : JSON.stringify(frame) } as MessageEvent)
  }

  serverClose(code: number): void {
    this.onclose?.({ code } as CloseEvent)
  }
}

const sessionReady = {
  type: 'session.ready',
  payload: { sessionId: 's-1', userId: 'u-1', heartbeatIntervalSec: 10 },
}

function workspaceRevoked(id: string) {
  return { type: 'access.revoked', payload: { scope: 'WORKSPACE', id } }
}

function setup() {
  const sockets: FakeSocket[] = []
  const frames: ServerFrame[] = []
  const statuses: SocketStatus[] = []
  const closes: number[] = []
  const actions: string[] = []
  const realtime = new RealtimeSocket({
    url: 'ws://test/api/v1/ws',
    random: () => 0.5,
    createSocket: (url) => {
      const socket = new FakeSocket(url)
      sockets.push(socket)
      return socket
    },
    onFrame: (frame) => frames.push(frame),
    onStatus: (status) => statuses.push(status),
    onClose: (code, action) => {
      closes.push(code)
      actions.push(action.kind)
    },
  })
  return { realtime, sockets, frames, statuses, closes, actions, socket: () => sockets[sockets.length - 1] }
}

describe('RealtimeSocket', () => {
  it('opens one socket on connect', () => {
    const { realtime, sockets, statuses } = setup()
    realtime.connect()
    realtime.connect()
    expect(sockets).toHaveLength(1)
    expect(sockets[0].url).toBe('ws://test/api/v1/ws')
    expect(statuses).toEqual(['connecting'])
  })

  it('selects the workspace after session.ready', () => {
    const { realtime, socket } = setup()
    realtime.selectWorkspace(WS)
    realtime.connect()
    expect(socket().sent).toEqual([])
    socket().receive(sessionReady)
    expect(realtime.currentStatus).toBe('connected')
    expect(socket().sent).toEqual([{ type: 'workspace.select', payload: { workspaceId: WS } }])
  })

  it('waits for a workspace when none is chosen yet', () => {
    const { realtime, socket } = setup()
    realtime.connect()
    socket().receive(sessionReady)
    expect(socket().sent).toEqual([])
    realtime.selectWorkspace(WS)
    expect(socket().sent).toEqual([{ type: 'workspace.select', payload: { workspaceId: WS } }])
  })

  it('becomes ready on workspace.selected for the chosen workspace', () => {
    const { realtime, socket } = setup()
    realtime.selectWorkspace(WS)
    realtime.connect()
    socket().receive(sessionReady)
    socket().receive({ type: 'workspace.selected', payload: { workspaceId: WS } })
    expect(realtime.currentStatus).toBe('ready')
  })

  it('ignores workspace.selected for an older selection', () => {
    const { realtime, socket } = setup()
    realtime.selectWorkspace(WS)
    realtime.connect()
    socket().receive(sessionReady)
    realtime.selectWorkspace(OTHER_WS)
    socket().receive({ type: 'workspace.selected', payload: { workspaceId: WS } })
    expect(realtime.currentStatus).toBe('connected')
    socket().receive({ type: 'workspace.selected', payload: { workspaceId: OTHER_WS } })
    expect(realtime.currentStatus).toBe('ready')
  })

  it('switching workspace sends a new select and leaves ready', () => {
    const { realtime, socket } = setup()
    realtime.selectWorkspace(WS)
    realtime.connect()
    socket().receive(sessionReady)
    socket().receive({ type: 'workspace.selected', payload: { workspaceId: WS } })
    realtime.selectWorkspace(OTHER_WS)
    expect(realtime.currentStatus).toBe('connected')
    expect(socket().sent).toHaveLength(2)
  })

  it('passes every valid frame to onFrame and skips invalid ones', () => {
    const { realtime, socket, frames } = setup()
    realtime.connect()
    socket().receive(sessionReady)
    socket().receive('not json')
    socket().receive({ type: 'heartbeat.ack', payload: { serverTimeUtc: '2026-12-03T10:00:00Z' } })
    expect(frames.map((f) => f.type)).toEqual(['session.ready', 'heartbeat.ack'])
  })

  it('reports a server close with its code', () => {
    const { realtime, socket, closes } = setup()
    realtime.connect()
    socket().serverClose(4001)
    expect(realtime.currentStatus).toBe('closed')
    expect(closes).toEqual([4001])
  })

  it('closes with 1000 on disconnect and does not report it as a server close', () => {
    const { realtime, socket, closes } = setup()
    realtime.connect()
    const first = socket()
    realtime.disconnect()
    expect(first.closedWith).toBe(1000)
    expect(realtime.currentStatus).toBe('closed')
    first.serverClose(1000)
    expect(closes).toEqual([])
  })

  it('can connect again after disconnect', () => {
    const { realtime, sockets } = setup()
    realtime.connect()
    realtime.disconnect()
    realtime.connect()
    expect(sockets).toHaveLength(2)
  })
})

describe('RealtimeSocket heartbeat', () => {
  const heartbeat = { type: 'heartbeat', payload: {} }
  const heartbeats = (socket: FakeSocket) => socket.sent.filter((f) => (f as { type: string }).type === 'heartbeat')

  beforeEach(() => {
    vi.useFakeTimers()
  })

  afterEach(() => {
    vi.useRealTimers()
  })

  it('does not send heartbeats before session.ready', () => {
    const { realtime, socket } = setup()
    realtime.connect()
    vi.advanceTimersByTime(30_000)
    expect(heartbeats(socket())).toEqual([])
  })

  it('sends a heartbeat every 10 s after session.ready', () => {
    const { realtime, socket } = setup()
    realtime.connect()
    socket().receive(sessionReady)
    vi.advanceTimersByTime(9_999)
    expect(heartbeats(socket())).toEqual([])
    vi.advanceTimersByTime(1)
    expect(heartbeats(socket())).toEqual([heartbeat])
    vi.advanceTimersByTime(20_000)
    expect(heartbeats(socket())).toHaveLength(3)
  })

  it('uses the interval from session.ready', () => {
    const { realtime, socket } = setup()
    realtime.connect()
    socket().receive({ ...sessionReady, payload: { ...sessionReady.payload, heartbeatIntervalSec: 5 } })
    vi.advanceTimersByTime(10_000)
    expect(heartbeats(socket())).toHaveLength(2)
  })

  it('does not double the timer on a repeated session.ready', () => {
    const { realtime, socket } = setup()
    realtime.connect()
    socket().receive(sessionReady)
    socket().receive(sessionReady)
    vi.advanceTimersByTime(10_000)
    expect(heartbeats(socket())).toHaveLength(1)
  })

  it('stops after the server closes the socket', () => {
    const { realtime, socket } = setup()
    realtime.connect()
    socket().receive(sessionReady)
    socket().serverClose(1000)
    vi.advanceTimersByTime(30_000)
    expect(heartbeats(socket())).toEqual([])
    expect(vi.getTimerCount()).toBe(0)
  })

  it('stops after disconnect', () => {
    const { realtime, socket } = setup()
    realtime.connect()
    socket().receive(sessionReady)
    realtime.disconnect()
    vi.advanceTimersByTime(30_000)
    expect(heartbeats(socket())).toEqual([])
    expect(vi.getTimerCount()).toBe(0)
  })
})

describe('RealtimeSocket reconnect', () => {
  beforeEach(() => {
    vi.useFakeTimers()
  })

  afterEach(() => {
    vi.useRealTimers()
  })

  it.each([1000, 4001])('does not reconnect after code %i', (code) => {
    const { realtime, socket, sockets } = setup()
    realtime.connect()
    socket().serverClose(code)
    vi.advanceTimersByTime(60_000)
    expect(sockets).toHaveLength(1)
    expect(realtime.currentStatus).toBe('closed')
  })

  it('tells the caller what the close means', () => {
    const { realtime, socket, actions } = setup()
    realtime.connect()
    socket().serverClose(4001)
    expect(actions).toEqual(['sign-in'])
  })

  it.each([1001, 1012])('reconnects immediately after code %i', (code) => {
    const { realtime, socket, sockets } = setup()
    realtime.connect()
    socket().receive(sessionReady)
    socket().serverClose(code)
    expect(realtime.currentStatus).toBe('reconnecting')
    vi.advanceTimersByTime(0)
    expect(sockets).toHaveLength(2)
    expect(realtime.currentStatus).toBe('connecting')
  })

  it('falls back to backoff when an immediate reconnect keeps failing', () => {
    const { realtime, socket, sockets } = setup()
    realtime.connect()
    socket().serverClose(1012)
    vi.advanceTimersByTime(0)
    socket().serverClose(1012)
    vi.advanceTimersByTime(999)
    expect(sockets).toHaveLength(2)
    vi.advanceTimersByTime(1)
    expect(sockets).toHaveLength(3)
  })

  it('waits 10 s after a rate limit close', () => {
    const { realtime, socket, sockets } = setup()
    realtime.connect()
    socket().serverClose(4029)
    vi.advanceTimersByTime(9_999)
    expect(sockets).toHaveLength(1)
    vi.advanceTimersByTime(1)
    expect(sockets).toHaveLength(2)
  })

  it('backs off 0.5, 1, 2, 4, 8, 8 s while the server stays down', () => {
    const { realtime, socket, sockets } = setup()
    realtime.connect()
    for (const [i, delay] of [500, 1000, 2000, 4000, 8000, 8000].entries()) {
      socket().serverClose(1006)
      vi.advanceTimersByTime(delay - 1)
      expect(sockets).toHaveLength(i + 1)
      vi.advanceTimersByTime(1)
      expect(sockets).toHaveLength(i + 2)
    }
  })

  it('starts backoff from 0.5 s again after a successful session', () => {
    const { realtime, socket, sockets } = setup()
    realtime.connect()
    socket().serverClose(1006)
    vi.advanceTimersByTime(500)
    socket().serverClose(1006)
    vi.advanceTimersByTime(1000)
    socket().receive(sessionReady)
    socket().serverClose(4008)
    vi.advanceTimersByTime(500)
    expect(sockets).toHaveLength(4)
  })

  it('selects the same workspace again after reconnecting', () => {
    const { realtime, socket } = setup()
    realtime.selectWorkspace(WS)
    realtime.connect()
    socket().receive(sessionReady)
    socket().serverClose(1012)
    vi.advanceTimersByTime(0)
    socket().receive(sessionReady)
    expect(socket().sent).toEqual([{ type: 'workspace.select', payload: { workspaceId: WS } }])
  })

  it('forgets the workspace and reconnects after access is revoked', () => {
    const { realtime, socket, sockets, actions } = setup()
    realtime.selectWorkspace(WS)
    realtime.connect()
    socket().receive(sessionReady)
    socket().serverClose(4003)
    expect(actions).toEqual(['select-workspace'])
    vi.advanceTimersByTime(0)
    expect(sockets).toHaveLength(2)
    socket().receive(sessionReady)
    expect(socket().sent).toEqual([])
  })

  it('does not report a revocation twice when the frame came before the close', () => {
    const { realtime, socket, frames, actions } = setup()
    realtime.selectWorkspace(WS)
    realtime.connect()
    socket().receive(sessionReady)
    socket().receive(workspaceRevoked(WS))
    socket().serverClose(4003)
    expect(frames[frames.length - 1].type).toBe('access.revoked')
    expect(actions).toEqual(['reconnect-now'])
    vi.advanceTimersByTime(0)
    socket().receive(sessionReady)
    expect(socket().sent).toEqual([])
  })

  it('keeps the workspace chosen between the revocation and the close', () => {
    const { realtime, socket } = setup()
    realtime.selectWorkspace(WS)
    realtime.connect()
    socket().receive(sessionReady)
    socket().receive(workspaceRevoked(WS))
    realtime.selectWorkspace(OTHER_WS)
    socket().serverClose(4003)
    vi.advanceTimersByTime(0)
    socket().receive(sessionReady)
    expect(socket().sent).toEqual([{ type: 'workspace.select', payload: { workspaceId: OTHER_WS } }])
  })

  it('still reports the close when the revoked frame was for another workspace', () => {
    const { realtime, socket, actions } = setup()
    realtime.selectWorkspace(WS)
    realtime.connect()
    socket().receive(sessionReady)
    socket().receive(workspaceRevoked(OTHER_WS))
    socket().serverClose(4003)
    expect(actions).toEqual(['select-workspace'])
  })

  it('reports a later revocation that has no frame', () => {
    const { realtime, socket, actions } = setup()
    realtime.selectWorkspace(WS)
    realtime.connect()
    socket().receive(sessionReady)
    socket().receive(workspaceRevoked(WS))
    socket().serverClose(4003)
    vi.advanceTimersByTime(0)
    realtime.selectWorkspace(OTHER_WS)
    socket().receive(sessionReady)
    socket().serverClose(4003)
    expect(actions).toEqual(['reconnect-now', 'select-workspace'])
  })

  it('cancels a pending reconnect on disconnect', () => {
    const { realtime, socket, sockets } = setup()
    realtime.connect()
    socket().serverClose(1006)
    realtime.disconnect()
    vi.advanceTimersByTime(60_000)
    expect(sockets).toHaveLength(1)
    expect(realtime.currentStatus).toBe('closed')
    expect(vi.getTimerCount()).toBe(0)
  })

  it('connects at once when connect is called during a pending reconnect', () => {
    const { realtime, socket, sockets } = setup()
    realtime.connect()
    socket().serverClose(1006)
    realtime.connect()
    expect(sockets).toHaveLength(2)
    vi.advanceTimersByTime(60_000)
    expect(sockets).toHaveLength(2)
  })
})
