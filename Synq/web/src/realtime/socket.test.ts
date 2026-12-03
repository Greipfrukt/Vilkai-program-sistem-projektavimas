import { describe, expect, it } from 'vitest'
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

function setup() {
  const sockets: FakeSocket[] = []
  const frames: ServerFrame[] = []
  const statuses: SocketStatus[] = []
  const closes: number[] = []
  const realtime = new RealtimeSocket({
    url: 'ws://test/api/v1/ws',
    createSocket: (url) => {
      const socket = new FakeSocket(url)
      sockets.push(socket)
      return socket
    },
    onFrame: (frame) => frames.push(frame),
    onStatus: (status) => statuses.push(status),
    onClose: (code) => closes.push(code),
  })
  return { realtime, sockets, frames, statuses, closes, socket: () => sockets[sockets.length - 1] }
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
