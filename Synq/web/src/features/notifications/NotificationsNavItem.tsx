import { NavLink } from 'react-router-dom'
import { unreadBadge, unreadTotal } from './notifications'
import { useNotifications } from './queries'
import './notifications.css'
import { Icon } from '../../components/Icon'

export function NotificationsNavItem({ workspaceId }: { workspaceId: string }) {
  const { data } = useNotifications(workspaceId, 'unread')
  const count = unreadTotal(data)
  const badge = unreadBadge(count)

  return (
    <NavLink to={`/w/${workspaceId}/notifications`} className="nav-item">
      <span className="nav-item__icon" aria-hidden>
        <Icon name="bell" />
      </span>
      <span className="nav-item__label">Notifications</span>
      {badge && (
        <span className="nav-item__badge" aria-label={`${count} unread`}>
          {badge}
        </span>
      )}
    </NavLink>
  )
}
