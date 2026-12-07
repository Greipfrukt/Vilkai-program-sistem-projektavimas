import { useState } from 'react'
import { NavLink } from 'react-router-dom'
import { Spinner } from '../../components/Spinner'
import { unreadBadge, type Conversation } from './conversations'
import { NewConversationDialog } from './NewConversationDialog'
import { useConversations } from './queries'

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

  return (
    <div className="nav-section">
      <div className="nav-section__head">
        <span>Direct messages</span>
        <button
          type="button"
          className="icon-btn"
          title="New message"
          aria-label="New message"
          onClick={() => setCreating(true)}
        >
          +
        </button>
      </div>
      {isPending && (
        <div style={{ padding: '4px 16px' }}>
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
          <span className="nav-item__icon" aria-hidden>
            {c.type === 'GROUP' ? '⋯' : '●'}
          </span>
          <span className="nav-item__label" title={c.name}>
            {c.name}
          </span>
          <UnreadBadge conversation={c} />
        </NavLink>
      ))}
      <NewConversationDialog workspaceId={workspaceId} open={creating} onClose={() => setCreating(false)} />
    </div>
  )
}
