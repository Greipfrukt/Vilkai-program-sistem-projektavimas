import { useQuery, useQueryClient } from '@tanstack/react-query'
import { api, call } from '../../api/client'
import { useRealtimeFrames } from '../../realtime/realtimeContext'
import { applyPresence, onlineUserIds, type PresenceList } from './presence'

export const presenceKey = (workspaceId: string) => ['ws', workspaceId, 'presence'] as const

export function useOnlineUsers(workspaceId: string): Set<string> {
  const { data } = useQuery({
    queryKey: presenceKey(workspaceId),
    queryFn: () =>
      call(api.GET('/workspaces/{workspaceId}/presence', { params: { path: { workspaceId } } })),
    select: onlineUserIds,
  })
  return data ?? EMPTY
}

const EMPTY = new Set<string>()

export function useLivePresence(workspaceId: string) {
  const queryClient = useQueryClient()
  useRealtimeFrames((frame) => {
    if (frame.type === 'presence.changed') {
      queryClient.setQueryData<PresenceList>(presenceKey(workspaceId), (data) => applyPresence(data, frame.payload))
    } else if (frame.type === 'workspace.selected' && frame.payload.workspaceId === workspaceId) {
      void queryClient.invalidateQueries({ queryKey: presenceKey(workspaceId) })
    }
  })
}
