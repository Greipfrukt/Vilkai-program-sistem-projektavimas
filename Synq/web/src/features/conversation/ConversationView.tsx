import { errorMessage } from '../../api/client'
import { Button } from '../../components/Button'
import { Alert, EmptyState } from '../../components/EmptyState'
import { LoadingScreen, Spinner } from '../../components/Spinner'
import { useChatScroll } from './chatScroll'
import type { Message } from './history'
import { MessageList } from './MessageList'
import { useMessageHistory } from './queries'
import './conversation.css'

type Props = {
  workspaceId: string
  conversationId: string
}

const NO_MESSAGES: Message[] = []

export function ConversationView({ workspaceId, conversationId }: Props) {
  const history = useMessageHistory(workspaceId, conversationId)
  const messages = history.data ?? NO_MESSAGES

  const loadOlder = () => {
    if (history.hasPreviousPage && !history.isFetchingPreviousPage && !history.isError) {
      void history.fetchPreviousPage()
    }
  }

  const scroll = useChatScroll(messages, (m) => m.id, loadOlder)

  if (history.isPending) {
    return <LoadingScreen label="Loading messages…" />
  }

  if (history.isError && messages.length === 0) {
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
      <div ref={scroll.ref} className="conversation__scroll" onScroll={scroll.onScroll}>
        {history.isFetchingPreviousPage && (
          <div className="conversation__top">
            <Spinner label="Loading older messages" />
          </div>
        )}
        {history.isFetchPreviousPageError && (
          <div className="conversation__top">
            <Alert>
              {errorMessage(history.error)}{' '}
              <Button variant="ghost" size="sm" onClick={() => history.fetchPreviousPage()}>
                Try again
              </Button>
            </Alert>
          </div>
        )}
        {!history.hasPreviousPage && messages.length > 0 && (
          <div className="conversation__top">This is the beginning of the conversation.</div>
        )}
        {messages.length === 0 ? (
          <EmptyState title="No messages yet">Be the first to say something.</EmptyState>
        ) : (
          <MessageList messages={messages} />
        )}
      </div>
    </div>
  )
}
