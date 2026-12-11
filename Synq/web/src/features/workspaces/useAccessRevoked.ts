import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'
import { useToast } from '../../components/toastContext'
import { isRevokedKey, isRevokedPath, withoutRevoked, withRevoked } from '../../realtime/accessRevoked'
import { useRealtimeFrames } from '../../realtime/realtimeContext'
import { channelKeys } from '../channels/queries'
import { conversationKeys } from '../conversation/queries'
import { notificationKeys } from '../notifications/queries'
import { keys } from './queries'

export function useAccessRevoked(workspaceId: string): boolean {
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const toast = useToast()
  const { pathname } = useLocation()
  const [revoked, setRevoked] = useState<ReadonlySet<string>>(() => new Set())

  useRealtimeFrames((frame) => {
    if (frame.type === 'conversation.created') {
      setRevoked((ids) => withoutRevoked(ids, frame.payload.id))
      return
    }
    if (frame.type !== 'access.revoked') return
    const event = frame.payload

    if (event.scope === 'WORKSPACE') {
      if (event.id !== workspaceId) {
        void queryClient.invalidateQueries({ queryKey: keys.myWorkspaces })
        return
      }
      void queryClient.resetQueries({ queryKey: keys.myWorkspaces })
      toast.show({ kind: 'info', message: 'You no longer have access to this workspace.' })
      navigate('/', { replace: true })
      queryClient.removeQueries({ predicate: (query) => isRevokedKey(query.queryKey, workspaceId, event) })
      return
    }

    setRevoked((ids) => withRevoked(ids, event.id))
    queryClient.removeQueries({ predicate: (query) => isRevokedKey(query.queryKey, workspaceId, event) })
    void queryClient.invalidateQueries({ queryKey: channelKeys.all(workspaceId) })
    void queryClient.invalidateQueries({ queryKey: conversationKeys.list(workspaceId) })
    void queryClient.invalidateQueries({ queryKey: notificationKeys.all(workspaceId) })
  })

  return isRevokedPath(pathname, workspaceId, revoked)
}
