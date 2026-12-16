import { Link, useOutletContext, useParams } from 'react-router-dom'
import { ApiError } from '../../api/client'
import { EmptyState } from '../../components/EmptyState'
import { AccessCard } from '../../layout/AccessCard'
import { Page } from '../../layout/AppLayout'
import type { WorkspaceOutletContext } from '../workspaces/WorkspaceLayout'
import { ConversationPageSkeleton } from './ConversationSkeleton'
import { ConversationView } from './ConversationView'
import { useConversation } from './queries'

export function DirectConversationPage() {
  const { workspace } = useOutletContext<WorkspaceOutletContext>()
  const { conversationId = '' } = useParams()
  const { data: conversation, error, isPending } = useConversation(workspace.id, conversationId)

  if (isPending) return <ConversationPageSkeleton label="Loading conversation…" />

  if (!conversation) {
    if (error instanceof ApiError && (error.status === 404 || error.status === 403)) {
      return (
        <AccessCard title="You don’t have access" to={`/w/${workspace.id}`} action="Back to my channels">
          This conversation doesn’t exist or you’re not part of it.
        </AccessCard>
      )
    }
    return (
      <Page title="Conversation">
        <EmptyState
          title="Could not load conversation"
          action={
            <Link to={`/w/${workspace.id}`} className="btn btn--secondary">
              Back to workspace
            </Link>
          }
        >
          Check your connection and try again.
        </EmptyState>
      </Page>
    )
  }

  const participants = conversation.participants?.length

  return (
    <Page
      title={
        <>
          {conversation.name}
          {conversation.type === 'GROUP' && participants ? (
            <span className="channel-header__meta"> · {participants} participants</span>
          ) : null}
        </>
      }
    >
      <div style={{ display: 'flex', flexDirection: 'column', height: '100%' }}>
        <ConversationView
          workspaceId={workspace.id}
          conversationId={conversation.id}
          canWrite
          composerPlaceholder={`Message ${conversation.name}`}
        />
      </div>
    </Page>
  )
}
