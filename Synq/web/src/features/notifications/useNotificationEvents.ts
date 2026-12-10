import { useQueryClient } from '@tanstack/react-query'
import { useCallback, useEffect, useRef } from 'react'
import { useLocation } from 'react-router-dom'
import { useToast } from '../../components/toastContext'
import type { ServerFrame } from '../../realtime/frames'
import { handleNotificationFrame, isConversationOpen } from './liveNotifications'
import { notificationText } from './notifications'
import { storeNotification } from './queries'

export function useNotificationEvents(): (frame: ServerFrame) => boolean {
  const queryClient = useQueryClient()
  const toast = useToast()
  const { pathname } = useLocation()
  const pathRef = useRef(pathname)

  useEffect(() => {
    pathRef.current = pathname
  }, [pathname])

  return useCallback(
    (frame: ServerFrame) =>
      handleNotificationFrame(frame, {
        isOpen: (notification) => isConversationOpen(pathRef.current, notification),
        store: (notification) => storeNotification(queryClient, notification),
        announce: (notification) =>
          toast.show({ kind: 'info', message: `${notificationText(notification)}: ${notification.preview}` }),
      }),
    [queryClient, toast],
  )
}
