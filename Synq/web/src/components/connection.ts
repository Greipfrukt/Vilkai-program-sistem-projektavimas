export type ConnectionState = {
  online: boolean
  connectionLost: boolean
}

export type ConnectionNotice = {
  kind: 'offline' | 'reconnecting'
  text: string
}

export function connectionNotice({ online, connectionLost }: ConnectionState): ConnectionNotice | null {
  if (!online) {
    return { kind: 'offline', text: 'You are offline. New messages and changes will not be saved until you reconnect.' }
  }
  if (connectionLost) {
    return { kind: 'reconnecting', text: 'Connection lost. Reconnecting…' }
  }
  return null
}
