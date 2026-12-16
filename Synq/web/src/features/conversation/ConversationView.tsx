import { useEffect, useState } from 'react'
import { errorMessage } from '../../api/client'
import { Button } from '../../components/Button'
import { Alert, EmptyState } from '../../components/EmptyState'
import { Spinner } from '../../components/Spinner'
import { useCurrentUser } from '../auth/authContext'
import { useChatScroll } from './chatScroll'
import { Composer } from './Composer'
import { ConversationSkeleton } from './ConversationSkeleton'
import { DisabledComposer } from './DisabledComposer'
import { setActiveConversation } from './conversations'
import type { Message } from './history'
import type { MessageActions } from './MessageItem'
import { MessageList } from './MessageList'
import { useOutbox } from './outboxStore'
import { PendingMessageItem } from './PendingMessageItem'
import { useDeleteMessage, useEditMessage, useMessageHistory, useToggleReaction } from './queries'
import { ThreadPanel } from './ThreadPanel'
import { useMarkRead } from './useMarkRead'
import { useMemberDirectory } from './useMemberDirectory'
import './conversation.css'

type Props = {
  workspaceId: string
  conversationId: string
  canWrite: boolean
  canModerate?: boolean
  composerPlaceholder: string
  readOnlyText?: string
}

const NO_MESSAGES: Message[] = []

export function ConversationView({
  workspaceId,
  conversationId,
  canWrite,
  canModerate = false,
  composerPlaceholder,
  readOnlyText,
}: Props) {
  const history = useMessageHistory(workspaceId, conversationId)
  const outbox = useOutbox(conversationId)
  const me = useCurrentUser()
  const directory = useMemberDirectory(workspaceId)
  const editMessage = useEditMessage(conversationId)
  const deleteMessage = useDeleteMessage(conversationId)
  const toggleReaction = useToggleReaction(conversationId)
  const messages = history.data ?? NO_MESSAGES
  const [thread, setThread] = useState<{ conversationId: string; rootId: string } | null>(null)
  const threadRoot =
    thread && thread.conversationId === conversationId ? messages.find((m) => m.id === thread.rootId) : undefined
  const mainPending = outbox.entries.filter((entry) => !entry.request.parentMessageId)

  const newestLoadedSeq = messages.length > 0 ? messages[messages.length - 1].seq : undefined
  useMarkRead(workspaceId, conversationId, history.isSuccess ? newestLoadedSeq : undefined)

  useEffect(() => {
    setActiveConversation(conversationId)
    return () => setActiveConversation(null)
  }, [conversationId])

  const loadOlder = () => {
    if (history.hasPreviousPage && !history.isFetchingPreviousPage && !history.isError) {
      void history.fetchPreviousPage()
    }
  }

  const scroll = useChatScroll(messages, (m) => m.id, loadOlder)

  const actions: MessageActions = {
    members: directory.members,
    rights: { canWrite, canModerate },
    edit: (message, text) => editMessage.mutateAsync({ message, text }),
    remove: (input) => deleteMessage.mutateAsync(input),
    react: (input) => toggleReaction.mutate(input),
  }
  const mainActions: MessageActions = {
    ...actions,
    openThread: (message) => setThread({ conversationId, rootId: message.id }),
  }

  if (history.isPending) {
    return (
      <ConversationSkeleton label="Loading messages…" composerText={canWrite ? undefined : (readOnlyText ?? null)} />
    )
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
    <div className="conversation-layout">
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
          {messages.length === 0 && mainPending.length === 0 ? (
            <EmptyState title="No messages yet">Be the first to say something.</EmptyState>
          ) : (
            <MessageList messages={messages} names={directory.names} myUserId={me.id} actions={mainActions}>
              {mainPending.map((entry) => (
                <PendingMessageItem
                  key={entry.request.clientRequestId}
                  entry={entry}
                  senderId={me.id}
                  senderName={me.displayName}
                  names={directory.names}
                  onRetry={() => outbox.retry(entry.request.clientRequestId)}
                  onDiscard={() => outbox.discard(entry.request.clientRequestId)}
                />
              ))}
            </MessageList>
          )}
        </div>
        {canWrite && (
          <Composer
            placeholder={composerPlaceholder}
            members={directory.members}
            onSend={(text) => outbox.send(text)}
          />
        )}
        {!canWrite && readOnlyText && <DisabledComposer text={readOnlyText} />}
      </div>
      {threadRoot && (
        <ThreadPanel
          key={threadRoot.id}
          workspaceId={workspaceId}
          conversationId={conversationId}
          root={threadRoot}
          names={directory.names}
          myUserId={me.id}
          myName={me.displayName}
          rootActions={actions}
          onClose={() => setThread(null)}
        />
      )}
    </div>
  )
}
