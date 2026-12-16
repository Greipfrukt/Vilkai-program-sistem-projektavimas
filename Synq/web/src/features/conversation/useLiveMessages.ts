import { useQueryClient, type QueryClient } from '@tanstack/react-query'
import { useEffect, useMemo } from 'react'
import { useRealtimeFrames } from '../../realtime/realtimeContext'
import { useCurrentUser } from '../auth/authContext'
import {
  activeConversation,
  applyNewMessage,
  applyReadState,
  hasConversation,
  type ConversationPage,
} from './conversations'
import { markDeleted, newestSeq, replaceMessage, setReactions, type HistoryData } from './history'
import { LiveMessages } from './liveMessages'
import { storeMessage, updateStoredMessages } from './messageStore'
import { resendOutbox } from './outboxStore'
import { conversationKeys, fetchMessagesAfter } from './queries'

function loadedConversations(queryClient: QueryClient, workspaceId: string): string[] {
  return queryClient
    .getQueryCache()
    .findAll({ queryKey: conversationKeys.all(workspaceId) })
    .map((query) => query.queryKey)
    .filter((key) => key.length === 5 && key[4] === 'messages')
    .map((key) => String(key[3]))
}

export function useLiveMessages(workspaceId: string) {
  const queryClient = useQueryClient()
  const me = useCurrentUser()

  const live = useMemo(() => {
    const key = (conversationId: string) => conversationKeys.messages(workspaceId, conversationId)
    return new LiveMessages({
      newestSeq: (conversationId) => newestSeq(queryClient.getQueryData<HistoryData>(key(conversationId))),
      show: (message) => storeMessage(queryClient, message),
      fetchAfter: fetchMessagesAfter,
    })
  }, [queryClient, workspaceId])

  useEffect(() => {
    const resend = () => resendOutbox(queryClient)
    window.addEventListener('online', resend)
    return () => window.removeEventListener('online', resend)
  }, [queryClient])

  useRealtimeFrames((frame) => {
    const listKey = conversationKeys.list(workspaceId)
    switch (frame.type) {
      case 'workspace.selected':
        if (frame.payload.workspaceId === workspaceId) {
          for (const conversationId of loadedConversations(queryClient, workspaceId)) {
            void live.catchUp(conversationId)
          }
          resendOutbox(queryClient)
          void queryClient.invalidateQueries({ queryKey: listKey })
        }
        break
      case 'message.created': {
        const message = frame.payload
        live.created(message)
        const list = queryClient.getQueryData<ConversationPage>(listKey)
        if (list && !hasConversation(list, message.conversationId)) {
          void queryClient.invalidateQueries({ queryKey: listKey })
        } else {
          const isOpen = activeConversation() === message.conversationId && document.visibilityState === 'visible'
          queryClient.setQueryData<ConversationPage>(listKey, (page) => applyNewMessage(page, message, me.id, isOpen))
        }
        break
      }
      case 'read-cursor.updated':
        queryClient.setQueryData<ConversationPage>(listKey, (page) => applyReadState(page, frame.payload))
        break
      case 'conversation.created':
        void queryClient.invalidateQueries({ queryKey: listKey })
        break
      case 'message.updated':
        updateStoredMessages(queryClient, frame.payload.conversationId, (data) => replaceMessage(data, frame.payload))
        break
      case 'message.deleted':
        updateStoredMessages(queryClient, frame.payload.conversationId, (data) =>
          markDeleted(data, frame.payload.messageId, frame.payload.deletedBy),
        )
        break
      case 'reaction.changed':
        updateStoredMessages(queryClient, frame.payload.conversationId, (data) =>
          setReactions(data, frame.payload.messageId, frame.payload.reactions),
        )
        break
    }
  })
}
