import { useState } from 'react'
import { NavLink } from 'react-router-dom'
import { Spinner } from '../../components/Spinner'
import { useCurrentUser } from '../auth/authContext'
import { useOnlineUsers } from '../presence/queries'
import { unreadBadge, type Conversation } from './conversations'
import { NewConversationDialog } from './NewConversationDialog'
import { useConversations } from './queries'
import { Icon } from '../../components/Icon'

export function UnreadBadge({ conversation }: { conversation: Conversation | undefined }) {
  const badge = unreadBadge(conversation)
  if (!badge) {
    return null
  }
  const mention = badge.startsWith('@')
  return (
    <span
      className={`nav-badge${mention ? ' nav-badge--mention' : ''}`}
      aria-label={mention ? `${conversation?.mentionCount} mentions` : `${conversation?.unreadCount} unread`}
    >
      {badge}
    </span>
  )
}

export function ConversationSidebarSection({ workspaceId }: { workspaceId: string }) {
  const { data, isPending, isError } = useConversations(workspaceId)
  const conversations = data?.items.filter((c) => c.type !== 'CHANNEL') ?? []
  const [creating, setCreating] = useState(false)
  const me = useCurrentUser()
  const online = useOnlineUsers(workspaceId)
  const otherIsOnline = (c: Conversation) =>
    c.type === 'DIRECT' && (c.participants ?? []).some((p) => p.userId !== me.id && online.has(p.userId))

  return (
    <div className="nav-section">
      <div className="nav-section__head">
        <span>Direct messages</span>
      </div>
      {isPending && (
        <div className="nav-section__status">
          <Spinner label="Loading conversations" />
        </div>
      )}
      {isError && <div className="nav-item muted">Could not load conversations</div>}
      {!isPending && !isError && conversations.length === 0 && <div className="nav-item muted">No conversations yet</div>}
      {conversations.map((c) => (
        <NavLink
          key={c.id}
          to={`/w/${workspaceId}/d/${c.id}`}
          className={`nav-item${c.unreadCount > 0 ? ' nav-item--unread' : ''}`}
        >
          {c.type === 'GROUP' ? (
            <span className="nav-item__icon" aria-hidden>
              <Icon name="users" />
            </span>
          ) : (
            <span className="nav-item__icon" aria-label={otherIsOnline(c) ? 'Online' : 'Offline'}>
              <span className={`presence-dot${otherIsOnline(c) ? ' presence-dot--online' : ''}`} />
            </span>
          )}
          <span className="nav-item__label" title={c.name}>
            {c.name}
          </span>
          <UnreadBadge conversation={c} />
        </NavLink>
      ))}
      <button type="button" className="nav-item nav-item--button" onClick={() => setCreating(true)}>
        <span className="nav-item__icon" aria-hidden>
          <Icon name="plus" />
        </span>
        <span className="nav-item__label">New message</span>
      </button>
      <NewConversationDialog workspaceId={workspaceId} open={creating} onClose={() => setCreating(false)} />
    </div>
  )
}
