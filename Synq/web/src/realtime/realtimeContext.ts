import { createContext, useContext, useEffect, useRef } from 'react'
import type { ServerFrame } from './frames'
import type { SocketStatus } from './socket'

export type FrameListener = (frame: ServerFrame) => void

export type RealtimeApi = {
  enabled: boolean
  status: SocketStatus
  connectionLost: boolean
  selectWorkspace: (workspaceId: string) => void
  subscribe: (listener: FrameListener) => () => void
}

export const RealtimeContext = createContext<RealtimeApi | null>(null)

export function useRealtime(): RealtimeApi {
  const ctx = useContext(RealtimeContext)
  if (!ctx) throw new Error('useRealtime must be used inside <RealtimeProvider>')
  return ctx
}

export function useRealtimeWorkspace(workspaceId: string) {
  const { selectWorkspace } = useRealtime()
  useEffect(() => {
    selectWorkspace(workspaceId)
  }, [selectWorkspace, workspaceId])
}

export function useRealtimeFrames(listener: FrameListener) {
  const { subscribe } = useRealtime()
  const latest = useRef(listener)
  useEffect(() => {
    latest.current = listener
  })
  useEffect(() => subscribe((frame) => latest.current(frame)), [subscribe])
}
