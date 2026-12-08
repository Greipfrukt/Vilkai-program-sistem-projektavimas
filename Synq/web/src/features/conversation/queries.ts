import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, ApiError, call, type Schemas } from '../../api/client'
import { useToast } from '../../components/toastContext'
import { applyReadState, type ConversationPage } from './conversations'
import {
  flattenHistory,
  HISTORY_PAGE_SIZE,
  markDeleted,
  olderPageParam,
  replaceMessage,
  setReactions,
  type HistoryData,
  type Message,
} from './history'
import { countedReplies } from './messageStore'
import { toggleReaction } from './reactions'
import { newerPageParam } from './threads'

export const conversationKeys = {
  all: (workspaceId: string) => ['ws', workspaceId, 'conversations'] as const,
  list: (workspaceId: string) => ['ws', workspaceId, 'conversations', 'list'] as const,
  detail: (workspaceId: string, conversationId: string) =>
    ['ws', workspaceId, 'conversations', conversationId, 'detail'] as const,
  messages: (workspaceId: string, conversationId: string) =>
    ['ws', workspaceId, 'conversations', conversationId, 'messages'] as const,
  thread: (workspaceId: string, conversationId: string, rootId: string) =>
    ['ws', workspaceId, 'conversations', conversationId, 'thread', rootId] as const,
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

export function useEditMessage(workspaceId: string, conversationId: string) {
  const queryClient = useQueryClient()
  const key = conversationKeys.messages(workspaceId, conversationId)
  const store = (message: Message) => queryClient.setQueryData<HistoryData>(key, (data) => replaceMessage(data, message))
  return useMutation({
    mutationFn: ({ message, text }: { message: Message; text: string }) =>
      call(
        api.PATCH('/messages/{messageId}', {
          params: { path: { messageId: message.id } },
          body: { text, expectedEditVersion: message.editVersion },
        }),
      ),
    onSuccess: store,
    onError: async (error, { message }) => {
      if (error instanceof ApiError && error.code === 'EDIT_CONFLICT') {
        const latest = await call(
          api.GET('/messages/{messageId}', { params: { path: { messageId: message.id } } }),
        ).catch(() => undefined)
        if (latest) {
          store(latest)
        }
      }
    },
  })
}

export type DeleteMessageInput = { message: Message; deletedBy: 'AUTHOR' | 'MODERATOR'; reason?: string }

export function useDeleteMessage(workspaceId: string, conversationId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ message, reason }: DeleteMessageInput) =>
      call(
        api.DELETE('/messages/{messageId}', {
          params: { path: { messageId: message.id }, query: reason ? { reason } : {} },
        }),
      ),
    onSuccess: (_result, { message, deletedBy }) => {
      queryClient.setQueryData<HistoryData>(conversationKeys.messages(workspaceId, conversationId), (data) =>
        markDeleted(data, message.id, deletedBy),
      )
    },
  })
}

export type ToggleReactionInput = { message: Message; emoji: string; add: boolean }

export function useToggleReaction(workspaceId: string, conversationId: string) {
  const queryClient = useQueryClient()
  const toast = useToast()
  const key = conversationKeys.messages(workspaceId, conversationId)
  const store = (messageId: string, reactions: Message['reactions']) =>
    queryClient.setQueryData<HistoryData>(key, (data) => setReactions(data, messageId, reactions))
  return useMutation({
    mutationFn: async ({ message, emoji, add }: ToggleReactionInput) => {
      const params = { path: { messageId: message.id, emoji } }
      if (add) {
        return call(api.PUT('/messages/{messageId}/reactions/{emoji}', { params }))
      }
      await call(api.DELETE('/messages/{messageId}/reactions/{emoji}', { params }))
      return undefined
    },
    onMutate: ({ message, emoji, add }) => {
      store(message.id, toggleReaction(message.reactions, emoji, add))
    },
    onSuccess: (reactions, { message }) => {
      if (reactions) {
        store(message.id, reactions)
      }
    },
    onError: (error, { message }) => {
      store(message.id, message.reactions)
      toast.error(error)
    },
  })
}

export function useThreadReplies(workspaceId: string, conversationId: string, rootId: string) {
  return useInfiniteQuery({
    queryKey: conversationKeys.thread(workspaceId, conversationId, rootId),
    queryFn: async ({ pageParam }) => {
      const slice = await call(
        api.GET('/messages/{messageId}/replies', {
          params: { path: { messageId: rootId }, query: { afterSeq: pageParam, limit: 100 } },
        }),
      )
      countedReplies.markKnown(slice.items)
      return slice
    },
    initialPageParam: 0,
    getNextPageParam: (newestPage, _pages, afterSeq) => newerPageParam(newestPage, afterSeq),
    select: (data) => flattenHistory(data.pages),
  })
}
