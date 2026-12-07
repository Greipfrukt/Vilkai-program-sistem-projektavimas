import { useInfiniteQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { api, call } from '../../api/client'
import { appendMessage, flattenHistory, HISTORY_PAGE_SIZE, olderPageParam, type HistoryData } from './history'

export const conversationKeys = {
  all: (workspaceId: string) => ['ws', workspaceId, 'conversations'] as const,
  messages: (workspaceId: string, conversationId: string) =>
    ['ws', workspaceId, 'conversations', conversationId, 'messages'] as const,
}

export function useMessageHistory(workspaceId: string, conversationId: string) {
  return useInfiniteQuery({
    queryKey: conversationKeys.messages(workspaceId, conversationId),
    queryFn: ({ pageParam }) =>
      call(
        api.GET('/conversations/{conversationId}/messages', {
          params: {
            path: { conversationId },
            query: { beforeSeq: pageParam, limit: HISTORY_PAGE_SIZE, thread: 'top' },
          },
        }),
      ),
    initialPageParam: undefined as number | undefined,
    getPreviousPageParam: (oldestPage) => olderPageParam(oldestPage),
    getNextPageParam: () => undefined,
    select: (data) => flattenHistory(data.pages),
  })
}

export function useSendMessage(workspaceId: string, conversationId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (text: string) =>
      call(
        api.POST('/conversations/{conversationId}/messages', {
          params: { path: { conversationId } },
          body: { clientRequestId: crypto.randomUUID(), text: text.trim() },
        }),
      ),
    onSuccess: (message) => {
      queryClient.setQueryData<HistoryData>(conversationKeys.messages(workspaceId, conversationId), (data) =>
        appendMessage(data, message),
      )
    },
  })
}
