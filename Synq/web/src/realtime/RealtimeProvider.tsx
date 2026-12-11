import { useQueryClient } from '@tanstack/react-query'
import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { useNavigate } from 'react-router-dom'
import { useToast } from '../components/toastContext'
import { useAuth } from '../features/auth/authContext'
import { keys } from '../features/workspaces/queries'
import type { CloseAction } from './closeCodes'
import { RealtimeContext, type FrameListener, type RealtimeApi } from './realtimeContext'
import { RealtimeSocket, type SocketStatus } from './socket'

const realtimeEnabled = import.meta.env.VITE_API_TARGET !== 'mock'

export function RealtimeProvider({ children }: { children: ReactNode }) {
  const [status, setStatus] = useState<SocketStatus>('idle')
  const [everConnected, setEverConnected] = useState(false)
  const listeners = useRef(new Set<FrameListener>())
  const onCloseAction = useRef<(action: CloseAction) => void>(() => {})

  const [socket] = useState(() =>
    realtimeEnabled
      ? new RealtimeSocket({
          onStatus: (next) => {
            setStatus(next)
            if (next === 'connected') setEverConnected(true)
          },
          onFrame: (frame) => listeners.current.forEach((listener) => listener(frame)),
          onClose: (_code, action) => onCloseAction.current(action),
        })
      : null,
  )

  const { signOut } = useAuth()
  const toast = useToast()
  const navigate = useNavigate()
  const queryClient = useQueryClient()

  useEffect(() => {
    onCloseAction.current = (action) => {
      if (action.kind === 'sign-in') {
        toast.show({ kind: 'info', message: 'Your session has expired. Please sign in again.' })
        void signOut().catch(() => {})
      } else if (action.kind === 'select-workspace') {
        toast.show({ kind: 'info', message: 'You no longer have access to this workspace.' })
        void queryClient.resetQueries({ queryKey: keys.myWorkspaces })
        navigate('/', { replace: true })
      }
    }
  })

  useEffect(() => {
    if (!socket) return
    socket.connect()
    return () => socket.disconnect()
  }, [socket])

  const selectWorkspace = useCallback((workspaceId: string) => socket?.selectWorkspace(workspaceId), [socket])

  const subscribe = useCallback((listener: FrameListener) => {
    listeners.current.add(listener)
    return () => {
      listeners.current.delete(listener)
    }
  }, [])

  const value = useMemo<RealtimeApi>(
    () => ({
      enabled: socket !== null,
      status,
      connectionLost: everConnected && (status === 'reconnecting' || status === 'connecting'),
      selectWorkspace,
      subscribe,
    }),
    [socket, status, everConnected, selectWorkspace, subscribe],
  )

  return <RealtimeContext.Provider value={value}>{children}</RealtimeContext.Provider>
}
