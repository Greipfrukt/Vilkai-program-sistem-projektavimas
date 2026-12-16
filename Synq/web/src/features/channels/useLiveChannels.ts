import { useQueryClient } from '@tanstack/react-query'
import { useRealtimeFrames } from '../../realtime/realtimeContext'
import { conversationKeys } from '../conversation/queries'
import { applyChannelUpdate } from './channelUpdate'
import { channelKeys, type Channel } from './queries'

export function useLiveChannels(workspaceId: string) {
  const queryClient = useQueryClient()

  useRealtimeFrames((frame) => {
    if (frame.type === 'workspace.selected' && frame.payload.workspaceId === workspaceId) {
      void queryClient.invalidateQueries({ queryKey: channelKeys.all(workspaceId) })
      return
    }
    if (frame.type !== 'channel.updated') return
    const update = frame.payload
    queryClient.setQueryData<Channel>(channelKeys.detail(workspaceId, update.channelId), (channel) =>
      applyChannelUpdate(channel, update),
    )
    void queryClient.invalidateQueries({ queryKey: channelKeys.all(workspaceId) })
    void queryClient.invalidateQueries({ queryKey: conversationKeys.list(workspaceId) })
  })
}
