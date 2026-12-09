import type { ServerFrame } from '../../realtime/frames'
import type { Notification } from './notifications'

export type LiveNotificationDeps = {
  isOpen: (notification: Notification) => boolean
  store: (notification: Notification) => void
  announce: (notification: Notification) => void
}

export function isConversationOpen(pathname: string, notification: Notification): boolean {
  const base = `/w/${notification.workspaceId}/`
  return ['c', 'd'].some((segment) => pathname === `${base}${segment}/${notification.conversationId}`)
}

export function handleNotificationFrame(frame: ServerFrame, deps: LiveNotificationDeps): boolean {
  if (frame.type !== 'notification.created') return false
  const notification = frame.payload
  deps.store(notification)
  if (!notification.read && !deps.isOpen(notification)) deps.announce(notification)
  return true
}
