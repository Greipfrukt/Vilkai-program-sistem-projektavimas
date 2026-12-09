import type { SocketStatus } from '../realtime/socket'
import { connectionNotice } from './connection'
import { useOnlineStatus } from './useOnlineStatus'

export function ConnectionBanner({ socket }: { socket?: SocketStatus }) {
  const online = useOnlineStatus()
  const notice = connectionNotice({ online, socket })

  return (
    <div role="status" aria-live="polite" className="connection-banner-region">
      {notice && <div className={`connection-banner connection-banner--${notice.kind}`}>{notice.text}</div>}
    </div>
  )
}
