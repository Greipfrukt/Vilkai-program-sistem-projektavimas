import { useRealtime } from './realtimeContext'

export function ConnectionBanner() {
  const { connectionLost } = useRealtime()
  if (!connectionLost) {
    return null
  }
  return (
    <div className="connection-banner" role="status">
      Connection lost. Reconnecting…
    </div>
  )
}
