import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, call, type Schemas } from '../../api/client'
import { applyReadState, type ConversationPage } from './conversations'
import { flattenHistory, HISTORY_PAGE_SIZE, olderPageParam } from './history'

export const conversationKeys = {
  all: (workspaceId: string) => ['ws', workspaceId, 'conversations'] as const,
  list: (workspaceId: string) => ['ws', workspaceId, 'conversations', 'list'] as const,
  detail: (workspaceId: string, conversationId: string) =>
    ['ws', workspaceId, 'conversations', conversationId, 'detail'] as const,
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

export function useConversations(workspaceId: string) {
  return useQuery({
    queryKey: conversationKeys.list(workspaceId),
    queryFn: () =>
      call(
        api.GET('/workspaces/{workspaceId}/conversations', {
          params: { path: { workspaceId }, query: { limit: 100 } },
        }),
      ),
  })
}

export function useConversation(workspaceId: string, conversationId: string) {
  const queryClient = useQueryClient()
  return useQuery({
    queryKey: conversationKeys.detail(workspaceId, conversationId),
    queryFn: () => call(api.GET('/conversations/{conversationId}', { params: { path: { conversationId } } })),
    placeholderData: () =>
      queryClient
        .getQueryData<ConversationPage>(conversationKeys.list(workspaceId))
        ?.items.find((c) => c.id === conversationId),
  })
}

export function useSetReadCursor(workspaceId: string, conversationId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (lastReadSeq: number) =>
      call(
        api.PUT('/conversations/{conversationId}/read-cursor', {
          params: { path: { conversationId } },
          body: { lastReadSeq },
        }),
      ),
    onSuccess: (state) => {
      queryClient.setQueryData<ConversationPage>(conversationKeys.list(workspaceId), (page) =>
        applyReadState(page, state),
      )
    },
  })
}

export function useCreateConversation(workspaceId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (participantUserIds: string[]) =>
      call(
        api.POST('/workspaces/{workspaceId}/conversations', {
          params: { path: { workspaceId } },
          body: { participantUserIds },
        }),
      ),
    onSuccess: (conversation) => {
      queryClient.setQueryData(conversationKeys.detail(workspaceId, conversation.id), conversation)
      return queryClient.invalidateQueries({ queryKey: conversationKeys.list(workspaceId) })
    },
  })
}
