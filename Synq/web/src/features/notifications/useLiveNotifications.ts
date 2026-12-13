import { useQueryClient } from '@tanstack/react-query'
import { useLocation } from 'react-router-dom'
import { useToast } from '../../components/toastContext'
import { useRealtimeFrames } from '../../realtime/realtimeContext'
import { handleNotificationFrame, isConversationOpen } from './liveNotifications'
import { notificationText } from './notifications'
import { storeNotification } from './queries'

export function useLiveNotifications() {
  const queryClient = useQueryClient()
  const toast = useToast()
  const { pathname } = useLocation()

  useRealtimeFrames((frame) => {
    handleNotificationFrame(frame, {
      isOpen: (notification) => isConversationOpen(pathname, notification),
      store: (notification) => storeNotification(queryClient, notification),
      announce: (notification) =>
        toast.show({ kind: 'info', message: `${notificationText(notification)}: ${notification.preview}` }),
    })
  })
}
