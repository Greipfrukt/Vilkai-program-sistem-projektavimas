import { useInfiniteQuery } from '@tanstack/react-query'
import { api, call, type Schemas } from '../../api/client'
import { flattenHistory, HISTORY_PAGE_SIZE, olderPageParam } from './history'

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

export function postMessage(conversationId: string, body: Schemas['SendMessageRequest']) {
  return call(api.POST('/conversations/{conversationId}/messages', { params: { path: { conversationId } }, body }))
}

export function fetchMessagesAfter(conversationId: string, afterSeq: number) {
  return call(
    api.GET('/conversations/{conversationId}/messages', {
      params: { path: { conversationId }, query: { afterSeq, limit: 100, thread: 'all' } },
    }),
  )
}
