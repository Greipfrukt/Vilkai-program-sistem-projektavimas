import type { QueryClient, QueryKey } from '@tanstack/react-query'
import { appendMessage, type HistoryData, type Message } from './history'
import { bumpReplyCount, CountedReplies } from './threads'

export const countedReplies = new CountedReplies()

function isConversationKey(key: QueryKey, conversationId: string, ...tail: string[]): boolean {
  return (
    key[0] === 'ws' &&
    key[2] === 'conversations' &&
    key[3] === conversationId &&
    key.length === 4 + tail.length &&
    tail.every((part, index) => key[4 + index] === part)
  )
}

export function storeMessage(queryClient: QueryClient, message: Message) {
  const conversationId = message.conversationId
  const parentId = message.parentMessageId
  if (!parentId) {
    queryClient.setQueriesData<HistoryData>(
      { predicate: (query) => isConversationKey(query.queryKey, conversationId, 'messages') },
      (data) => appendMessage(data, message),
    )
    return
  }
  queryClient.setQueriesData<HistoryData>(
    { predicate: (query) => isConversationKey(query.queryKey, conversationId, 'thread', parentId) },
    (data) => appendMessage(data, message),
  )
  if (countedReplies.isNew(message)) {
    queryClient.setQueriesData<HistoryData>(
      { predicate: (query) => isConversationKey(query.queryKey, conversationId, 'messages') },
      (data) => bumpReplyCount(data, message),
    )
  }
}
