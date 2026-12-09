import type { SocketStatus } from '../realtime/socket'

export type ConnectionState = {
  online: boolean
  socket?: SocketStatus
}

export type ConnectionNotice = {
  kind: 'offline' | 'reconnecting'
  text: string
}

export function connectionNotice({ online, socket }: ConnectionState): ConnectionNotice | null {
  if (!online) {
    return { kind: 'offline', text: 'You are offline. New messages and changes will not be saved until you reconnect.' }
  }
  if (socket === 'reconnecting') {
    return { kind: 'reconnecting', text: 'Connection lost. Reconnecting…' }
  }
  return null
}
