import { useState } from 'react'
import { Link, useNavigate, useOutletContext, useParams } from 'react-router-dom'
import { ApiError } from '../../api/client'
import { Button } from '../../components/Button'
import { Alert, EmptyState } from '../../components/EmptyState'
import { LoadingScreen } from '../../components/Spinner'
import { useToast } from '../../components/toastContext'
import { Page } from '../../layout/AppLayout'
import { useCurrentUser } from '../auth/authContext'
import type { WorkspaceOutletContext } from '../workspaces/WorkspaceLayout'
import { ChannelSettingsDialog } from './ChannelSettingsDialog'
import { ParticipantsPanel } from './ParticipantsPanel'
import { useChannel, useJoinChannel } from './queries'
import './channels.css'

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
  const navigate = useNavigate()
  const [showPeople, setShowPeople] = useState(false)
  const [settingsOpen, setSettingsOpen] = useState(false)

  if (isPending) return <LoadingScreen label="Loading channel…" />

  if (!channel) {
    const hidden = error instanceof ApiError && (error.status === 404 || error.status === 403)
    return (
      <Page title="Channel">
        <EmptyState
          title={hidden ? 'Channel not found' : 'Could not load channel'}
          action={
            <Link to={`/w/${workspace.id}/channels`} className="btn btn--secondary">
              Browse channels
            </Link>
          }
        >
          {hidden ? 'It does not exist or you do not have access.' : 'Check your connection and try again.'}
        </EmptyState>
      </Page>
    )
  }

  const canJoin = channel.visibility === 'PUBLIC' && !channel.myAccess.isParticipant && !channel.archived

  return (
    <Page
      title={
        <>
          {channel.visibility === 'PRIVATE' ? '🔒 ' : '# '}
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
    >
      <div style={{ display: 'flex', flexDirection: 'column', gap: 12, minHeight: '100%' }}>
        {/* FR-019: archyvuotas kanalas – tik skaitymui */}
        {channel.archived && (
          <Alert kind="info">
            This channel was archived
            {channel.archivedAtUtc ? ` on ${new Date(channel.archivedAtUtc).toLocaleDateString()}` : ''}. You can
            read its history but not post.
          </Alert>
        )}
        {canJoin && <Alert kind="info">You are previewing this channel. Join to post messages.</Alert>}
        {showPeople && <ParticipantsPanel workspaceId={workspace.id} channel={channel} />}

        {/* A-04 (Artūras): <ConversationView conversationId={channel.id} canWrite={channel.myAccess.canWrite} /> */}
        <div className="channel-placeholder">
          <div>
            <strong>Messages will appear here</strong>
            <p style={{ margin: '4px 0 12px' }}>The conversation view is part of A-04.</p>
            <Button variant="ghost" size="sm" onClick={() => navigate(`/w/${workspace.id}/members`)}>
              See workspace members
            </Button>
          </div>
        </div>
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
