import { useEffect, useRef } from 'react'
import { errorMessage } from '../../api/client'
import { Button } from '../../components/Button'
import { Alert } from '../../components/EmptyState'
import { Spinner } from '../../components/Spinner'
import { useChatScroll } from './chatScroll'
import { Composer } from './Composer'
import type { Message } from './history'
import { MessageItem, type MessageActions } from './MessageItem'
import { MessageList } from './MessageList'
import { useOutbox } from './outboxStore'
import { PendingMessageItem } from './PendingMessageItem'
import { useThreadReplies } from './queries'

type Props = {
  workspaceId: string
  conversationId: string
  root: Message
  names: Map<string, string>
  myUserId: string
  myName: string
  rootActions: MessageActions
  onClose: () => void
}

const NO_REPLIES: Message[] = []
const noop = () => {}

export function ThreadPanel({ workspaceId, conversationId, root, names, myUserId, myName, rootActions, onClose }: Props) {
  const replies = useThreadReplies(workspaceId, conversationId, root.id)
  const outbox = useOutbox(conversationId)
  const items = replies.data ?? NO_REPLIES
  const pending = outbox.entries.filter((entry) => entry.request.parentMessageId === root.id)
  const scroll = useChatScroll(items, (m) => m.id, noop)
  const panel = useRef<HTMLElement>(null)
  const canReply = rootActions.rights.canWrite && !root.deleted

  useEffect(() => {
    if (replies.hasNextPage && !replies.isFetchingNextPage && !replies.isError) {
      void replies.fetchNextPage()
    }
  }, [replies])

  useEffect(() => {
    const target =
      panel.current?.querySelector<HTMLElement>('textarea') ?? panel.current?.querySelector<HTMLElement>('.thread__close')
    target?.focus()
  }, [root.id])

  const count = Math.max(root.replyCount, items.length)

  return (
    <aside ref={panel} className="thread" aria-label="Thread">
      <header className="thread__header">
        <h2 className="thread__title">Thread</h2>
        <button type="button" className="icon-btn thread__close" aria-label="Close thread" onClick={onClose}>
          ×
        </button>
      </header>
      <div ref={scroll.ref} className="thread__scroll" onScroll={scroll.onScroll}>
        <ol className="message-list">
          <MessageItem message={root} names={names} myUserId={myUserId} actions={rootActions} />
        </ol>
        <div className="thread__divider">{count === 1 ? '1 reply' : `${count} replies`}</div>
        {replies.isPending ? (
          <div className="conversation__top">
            <Spinner label="Loading replies" />
          </div>
        ) : replies.isError && items.length === 0 ? (
          <Alert>
            {errorMessage(replies.error)}{' '}
            <Button variant="ghost" size="sm" onClick={() => replies.refetch()}>
              Try again
            </Button>
          </Alert>
        ) : (
          <MessageList messages={items} names={names} myUserId={myUserId} actions={rootActions}>
            {pending.map((entry) => (
              <PendingMessageItem
                key={entry.request.clientRequestId}
                entry={entry}
                senderId={myUserId}
                senderName={myName}
                names={names}
                onRetry={() => outbox.retry(entry.request.clientRequestId)}
                onDiscard={() => outbox.discard(entry.request.clientRequestId)}
              />
            ))}
          </MessageList>
        )}
      </div>
      {canReply && (
        <Composer placeholder="Reply…" members={rootActions.members} onSend={(text) => outbox.send(text, root.id)} />
      )}
    </aside>
  )
}
