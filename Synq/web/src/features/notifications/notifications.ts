import type { InfiniteData } from '@tanstack/react-query'
import type { Schemas } from '../../api/client'

export type Notification = Schemas['Notification']
export type NotificationPage = Schemas['NotificationPage']
export type NotificationPages = InfiniteData<NotificationPage, number>
export type NotificationFilter = 'unread' | 'all'

export const NOTIFICATION_LIMITS = { pageSize: 20, badgeMax: 99 } as const

const MINUTE = 60_000
const HOUR = 60 * MINUTE
const DAY = 24 * HOUR

export function notificationText(notification: Notification): string {
  const name = notification.actor.displayName
  return notification.type === 'MENTION' ? `${name} mentioned you` : `${name} sent you a message`
}

export function notificationPath(
  workspaceId: string,
  notification: Notification,
  channelIds: ReadonlySet<string>,
): string {
  const segment = channelIds.has(notification.conversationId) ? 'c' : 'd'
  return `/w/${workspaceId}/${segment}/${notification.conversationId}`
}

export function unreadBadge(count: number): string | null {
  if (count <= 0) return null
  return count > NOTIFICATION_LIMITS.badgeMax ? `${NOTIFICATION_LIMITS.badgeMax}+` : String(count)
}

export function formatNotificationTime(createdAtUtc: string, now: number = Date.now()): string {
  const created = new Date(createdAtUtc)
  const elapsed = now - created.getTime()
  if (elapsed < MINUTE) return 'now'
  if (elapsed < HOUR) return `${Math.floor(elapsed / MINUTE)}m`
  if (elapsed < DAY) return `${Math.floor(elapsed / HOUR)}h`
  if (elapsed < 7 * DAY) return `${Math.floor(elapsed / DAY)}d`
  return created.toLocaleDateString()
}

export function nextNotificationOffset(lastPage: NotificationPage, pages: NotificationPage[]): number | undefined {
  const loaded = pages.reduce((sum, page) => sum + page.items.length, 0)
  if (lastPage.items.length === 0 || loaded >= lastPage.total) return undefined
  return lastPage.offset + lastPage.items.length
}

export function unreadTotal(data: { pages: NotificationPage[] } | undefined): number {
  return data?.pages[0]?.unreadTotal ?? 0
}

function mapPages(
  data: NotificationPages,
  update: (page: NotificationPage, index: number) => NotificationPage,
): NotificationPages {
  return { ...data, pages: data.pages.map(update) }
}

export function markReadInPages(data: NotificationPages, notificationId: string): NotificationPages {
  const target = data.pages.flatMap((page) => page.items).find((item) => item.id === notificationId)
  if (!target || target.read) return data
  return mapPages(data, (page) => ({
    ...page,
    unreadTotal: Math.max(0, page.unreadTotal - 1),
    items: page.items.map((item) => (item.id === notificationId ? { ...item, read: true } : item)),
  }))
}

export function markAllReadInPages(data: NotificationPages): NotificationPages {
  return mapPages(data, (page) => ({
    ...page,
    unreadTotal: 0,
    items: page.items.map((item) => (item.read ? item : { ...item, read: true })),
  }))
}

export function insertNotification(data: NotificationPages, notification: Notification): NotificationPages {
  if (data.pages.some((page) => page.items.some((item) => item.id === notification.id))) return data
  const unread = notification.read ? 0 : 1
  return mapPages(data, (page, index) => ({
    ...page,
    total: page.total + 1,
    unreadTotal: page.unreadTotal + unread,
    items: index === 0 ? [notification, ...page.items] : page.items,
  }))
}
