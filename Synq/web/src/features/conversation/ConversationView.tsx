import { errorMessage } from '../../api/client'
import { Button } from '../../components/Button'
import { Alert, EmptyState } from '../../components/EmptyState'
import { LoadingScreen } from '../../components/Spinner'
import { MessageList } from './MessageList'
import { useMessageHistory } from './queries'
import './conversation.css'

type Props = {
  workspaceId: string
  conversationId: string
}

export function ConversationView({ workspaceId, conversationId }: Props) {
  const history = useMessageHistory(workspaceId, conversationId)

  if (history.isPending) {
    return <LoadingScreen label="Loading messages…" />
  }

  if (history.isError) {
    return (
      <div className="conversation">
        <Alert>
          {errorMessage(history.error)}{' '}
          <Button variant="ghost" size="sm" onClick={() => history.refetch()}>
            Try again
          </Button>
        </Alert>
      </div>
    )
  }

  return (
    <div className="conversation">
      {history.data.length === 0 ? (
        <EmptyState title="No messages yet">Be the first to say something.</EmptyState>
      ) : (
        <MessageList messages={history.data} />
      )}
    </div>
  )
}
