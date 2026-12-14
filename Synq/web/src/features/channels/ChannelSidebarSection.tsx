import { useState } from 'react'
import { NavLink } from 'react-router-dom'
import { Spinner } from '../../components/Spinner'
import { UnreadBadge } from '../conversation/ConversationSidebarSection'
import { useConversations } from '../conversation/queries'
import { canManageWorkspace, type Workspace } from '../workspaces/queries'
import { CreateChannelDialog } from './CreateChannelDialog'
import { useJoinedChannels } from './queries'
import { Icon } from '../../components/Icon'

/** Šoninio meniu skyrius „Channels“: kanalai, kuriuose dalyvauju, katalogas ir kūrimas. */
export function ChannelSidebarSection({ workspace }: { workspace: Workspace }) {
  const { data: channels, isPending, isError } = useJoinedChannels(workspace.id)
  const { data: conversations } = useConversations(workspace.id)
  const [creating, setCreating] = useState(false)
  const canCreate = canManageWorkspace(workspace.myRole)
  const base = `/w/${workspace.id}`

  return (
    <div className="nav-section">
      <div className="nav-section__head">
        <span>Channels</span>
      </div>

      {isPending && (
        <div className="nav-section__status">
          <Spinner label="Loading channels" />
        </div>
      )}
      {isError && <div className="nav-item muted">Could not load channels</div>}

      {channels?.map((c) => {
        const conversation = conversations?.items.find((x) => x.id === c.id)
        return (
          <NavLink
            key={c.id}
            to={`${base}/c/${c.id}`}
            className={`nav-item${conversation && conversation.unreadCount > 0 ? ' nav-item--unread' : ''}`}
          >
            <span className="nav-item__icon" aria-label={c.visibility === 'PRIVATE' ? 'Private' : 'Public'}>
              <Icon name={c.visibility === 'PRIVATE' ? 'lock' : 'hash'} />
            </span>
            <span className="nav-item__label">{c.name}</span>
            <UnreadBadge conversation={conversation} />
          </NavLink>
        )
      })}

      <NavLink to={`${base}/channels`} end className="nav-item">
        <span className="nav-item__icon" aria-hidden>
          <Icon name="compass" />
        </span>
        <span className="nav-item__label">Browse channels</span>
      </NavLink>

      {/* Kurti kanalus gali tik savininkas ir administratoriai (FR-009) */}
      {canCreate && (
        <button type="button" className="nav-item nav-item--button" onClick={() => setCreating(true)}>
          <span className="nav-item__icon" aria-hidden>
            <Icon name="plus" />
          </span>
          <span className="nav-item__label">Add channel</span>
        </button>
      )}

      {canCreate && <CreateChannelDialog workspaceId={workspace.id} open={creating} onClose={() => setCreating(false)} />}
    </div>
  )
}
