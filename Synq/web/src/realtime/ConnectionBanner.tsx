import { connectionNotice } from '../components/connection'
import { useOnlineStatus } from '../components/useOnlineStatus'
import { useRealtime } from './realtimeContext'

export function ConnectionBanner() {
  const { connectionLost } = useRealtime()
  const online = useOnlineStatus()
  const notice = connectionNotice({ online, connectionLost })

  return (
    <div role="status" aria-live="polite" className="connection-banner-region">
      {notice && <div className={`connection-banner connection-banner--${notice.kind}`}>{notice.text}</div>}
    </div>
  )
}
