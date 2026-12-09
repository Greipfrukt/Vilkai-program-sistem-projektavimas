import { keepPreviousData, useInfiniteQuery } from '@tanstack/react-query'
import { api, call } from '../../api/client'
import { nextSearchOffset, SEARCH_LIMITS, type SearchRequest } from './search'

export const searchKeys = {
  messages: (workspaceId: string, request: SearchRequest | null) =>
    ['ws', workspaceId, 'search', 'messages', request] as const,
}

export function useSearchMessages(workspaceId: string, request: SearchRequest | null) {
  return useInfiniteQuery({
    queryKey: searchKeys.messages(workspaceId, request),
    queryFn: ({ pageParam }) =>
      call(
        api.GET('/workspaces/{workspaceId}/search/messages', {
          params: {
            path: { workspaceId },
            query: { ...request!, offset: pageParam, limit: SEARCH_LIMITS.pageSize },
          },
        }),
      ),
    initialPageParam: 0,
    getNextPageParam: nextSearchOffset,
    enabled: request !== null,
    placeholderData: keepPreviousData,
  })
}
