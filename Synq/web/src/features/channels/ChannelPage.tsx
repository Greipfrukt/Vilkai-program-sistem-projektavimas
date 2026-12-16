import { useState } from 'react'
import { Link, useOutletContext, useParams } from 'react-router-dom'
import { ApiError } from '../../api/client'
import { Button } from '../../components/Button'
import { Alert, EmptyState } from '../../components/EmptyState'
import { AccessCard } from '../../layout/AccessCard'
import { useToast } from '../../components/toastContext'
import { Page } from '../../layout/AppLayout'
import { useCurrentUser } from '../auth/authContext'
import { ConversationPageSkeleton } from '../conversation/ConversationSkeleton'
import { ConversationView } from '../conversation/ConversationView'
import type { WorkspaceOutletContext } from '../workspaces/WorkspaceLayout'
import { ChannelSettingsDialog } from './ChannelSettingsDialog'
import { ParticipantsPanel } from './ParticipantsPanel'
import { useChannel, useJoinChannel } from './queries'
import './channels.css'
import { Icon } from '../../components/Icon'

/**
 * /w/:workspaceId/c/:channelId – kanalo rėmas.
 * Žinutės ir rašymo laukas – Artūro pokalbio vaizdas (A-04); CHANNEL pokalbio id = channelId.
 */
export function ChannelPage() {
  const { workspace } = useOutletContext<WorkspaceOutletContext>()
  const { channelId = '' } = useParams()
  const { data: channel, error, isPending } = useChannel(workspace.id, channelId)
  const join = useJoinChannel(workspace.id)
  const me = useCurrentUser()
  const toast = useToast()
  const [showPeople, setShowPeople] = useState(false)
  const [settingsOpen, setSettingsOpen] = useState(false)

  if (isPending) return <ConversationPageSkeleton label="Loading channel…" />

  if (!channel) {
    if (error instanceof ApiError && (error.status === 404 || error.status === 403)) {
      return (
        <AccessCard title="You don’t have access" to={`/w/${workspace.id}`} action="Back to my channels">
          This channel doesn’t exist or you don’t have access to it.
        </AccessCard>
      )
    }
    return (
      <Page title="Channel">
        <EmptyState
          title="Could not load channel"
          action={
            <Link to={`/w/${workspace.id}/channels`} className="btn btn--secondary">
              Browse channels
            </Link>
          }
        >
          Check your connection and try again.
        </EmptyState>
      </Page>
    )
  }

  const canJoin = channel.visibility === 'PUBLIC' && !channel.myAccess.isParticipant && !channel.archived

  return (
    <Page
      title={
        <>
          <Icon name={channel.visibility === 'PRIVATE' ? 'lock' : 'hash'} />
          {channel.name}{' '}
          <span className="channel-header__meta">
            · {channel.participantCount} {channel.participantCount === 1 ? 'participant' : 'participants'}
          </span>
        </>
      }
      actions={
        <span style={{ display: 'flex', gap: 8 }}>
          {canJoin && (
            <Button
              size="sm"
              loading={join.isPending}
              onClick={() => join.mutate({ channelId: channel.id, userId: me.id }, { onError: (e) => toast.error(e) })}
            >
              Join channel
            </Button>
          )}
          <Button
            variant={showPeople ? 'secondary' : 'ghost'}
            size="sm"
            aria-pressed={showPeople}
            onClick={() => setShowPeople((v) => !v)}
          >
            People
          </Button>
          {channel.myAccess.canManage && !channel.archived && (
            <Button variant="ghost" size="sm" onClick={() => setSettingsOpen(true)}>
              Settings
            </Button>
          )}
        </span>
      }
      notice={
        /* FR-019: archyvuotas kanalas – tik skaitymui */
        channel.archived && (
          <>
            This channel was archived
            {channel.archivedAtUtc ? ` on ${new Date(channel.archivedAtUtc).toLocaleDateString()}` : ''}. You can read
            its history but not post.
          </>
        )
      }
    >
      <div style={{ display: 'flex', flexDirection: 'column', gap: 12, height: '100%' }}>
        {canJoin && <Alert kind="info">You are previewing this channel. Join to post messages.</Alert>}
        {showPeople && <ParticipantsPanel workspaceId={workspace.id} channel={channel} />}

        <ConversationView
          workspaceId={workspace.id}
          conversationId={channel.id}
          canWrite={channel.myAccess.canWrite && !channel.archived}
          canModerate={channel.myAccess.canManage && channel.myAccess.canRead}
          composerPlaceholder={`Message #${channel.name}`}
          readOnlyText={channel.archived ? 'You can’t send messages in an archived channel' : undefined}
        />
      </div>
      {channel.myAccess.canManage && (
        <ChannelSettingsDialog
          key={channel.name}
          workspaceId={workspace.id}
          channel={channel}
          open={settingsOpen}
          onClose={() => setSettingsOpen(false)}
        />
      )}
    </Page>
  )
}
