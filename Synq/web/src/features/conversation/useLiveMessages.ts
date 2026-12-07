import { useQueryClient } from '@tanstack/react-query'
import { useMemo } from 'react'
import { useRealtimeFrames } from '../../realtime/realtimeContext'
import { appendMessage, markDeleted, newestSeq, replaceMessage, type HistoryData } from './history'
import { LiveMessages } from './liveMessages'
import { conversationKeys, fetchMessagesAfter } from './queries'

export function useLiveMessages(workspaceId: string) {
  const queryClient = useQueryClient()

  const live = useMemo(() => {
    const key = (conversationId: string) => conversationKeys.messages(workspaceId, conversationId)
    return new LiveMessages({
      newestSeq: (conversationId) => newestSeq(queryClient.getQueryData<HistoryData>(key(conversationId))),
      show: (message) =>
        queryClient.setQueryData<HistoryData>(key(message.conversationId), (data) => appendMessage(data, message)),
      fetchAfter: fetchMessagesAfter,
    })
  }, [queryClient, workspaceId])

  useRealtimeFrames((frame) => {
    const key = (conversationId: string) => conversationKeys.messages(workspaceId, conversationId)
    switch (frame.type) {
      case 'message.created':
        live.created(frame.payload)
        break
      case 'message.updated':
        queryClient.setQueryData<HistoryData>(key(frame.payload.conversationId), (data) =>
          replaceMessage(data, frame.payload),
        )
        break
      case 'message.deleted':
        queryClient.setQueryData<HistoryData>(key(frame.payload.conversationId), (data) =>
          markDeleted(data, frame.payload.messageId, frame.payload.deletedBy),
        )
        break
    }
  })
}
