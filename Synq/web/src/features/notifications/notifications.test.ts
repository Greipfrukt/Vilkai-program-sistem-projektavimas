import { describe, expect, it } from 'vitest'
import {
  formatNotificationTime,
  insertNotification,
  markAllReadInPages,
  markReadInPages,
  nextNotificationOffset,
  notificationPath,
  notificationText,
  unreadBadge,
  unreadTotal,
  type Notification,
  type NotificationPage,
  type NotificationPages,
} from './notifications'

const WS = 'ws-1'

function notification(id: string, overrides: Partial<Notification> = {}): Notification {
  return {
    id,
    type: 'MENTION',
    workspaceId: WS,
    conversationId: 'conv-1',
    messageId: `msg-${id}`,
    actor: { userId: 'user-1', displayName: 'Ana' },
    preview: 'hello',
    read: false,
    createdAtUtc: '2026-12-09T10:00:00Z',
    ...overrides,
  }
}

function page(items: Notification[], meta: Partial<NotificationPage> = {}): NotificationPage {
  return {
    total: items.length,
    offset: 0,
    limit: 20,
    unreadTotal: items.filter((item) => !item.read).length,
    items,
    ...meta,
  }
}

function pages(...list: NotificationPage[]): NotificationPages {
  return { pages: list, pageParams: list.map((p) => p.offset) }
}

describe('notificationText', () => {
  it('describes a mention', () => {
    expect(notificationText(notification('1'))).toBe('Ana mentioned you')
  })

  it('describes a direct message', () => {
    expect(notificationText(notification('1', { type: 'DIRECT_MESSAGE' }))).toBe('Ana sent you a message')
  })
})

describe('notificationPath', () => {
  it('opens a channel when the conversation is a known channel', () => {
    expect(notificationPath(WS, notification('1'), new Set(['conv-1']))).toBe('/w/ws-1/c/conv-1')
  })

  it('opens a direct conversation otherwise', () => {
    expect(notificationPath(WS, notification('1'), new Set())).toBe('/w/ws-1/d/conv-1')
  })
})

describe('unreadBadge', () => {
  it.each([
    [0, null],
    [-1, null],
    [1, '1'],
    [99, '99'],
    [100, '99+'],
  ])('shows %i as %s', (count, expected) => {
    expect(unreadBadge(count)).toBe(expected)
  })
})

describe('formatNotificationTime', () => {
  const created = '2026-12-09T10:00:00Z'
  const at = (ms: number) => Date.parse(created) + ms

  it.each([
    [30_000, 'now'],
    [5 * 60_000, '5m'],
    [3 * 3_600_000, '3h'],
    [2 * 86_400_000, '2d'],
  ])('shows %i ms ago as %s', (elapsed, expected) => {
    expect(formatNotificationTime(created, at(elapsed))).toBe(expected)
  })

  it('shows a date after a week', () => {
    expect(formatNotificationTime(created, at(8 * 86_400_000))).toBe(new Date(created).toLocaleDateString())
  })
})

describe('nextNotificationOffset', () => {
  it('continues after the loaded items', () => {
    const first = page([notification('1'), notification('2')], { total: 5 })
    expect(nextNotificationOffset(first, [first])).toBe(2)
  })

  it('stops when everything is loaded', () => {
    const first = page([notification('1'), notification('2')], { total: 2 })
    expect(nextNotificationOffset(first, [first])).toBeUndefined()
  })

  it('stops on an empty page', () => {
    const empty = page([], { total: 10, offset: 20 })
    expect(nextNotificationOffset(empty, [empty])).toBeUndefined()
  })
})

describe('unreadTotal', () => {
  it('reads the first page', () => {
    expect(unreadTotal(pages(page([notification('1')], { unreadTotal: 7 })))).toBe(7)
  })

  it('is 0 without data', () => {
    expect(unreadTotal(undefined)).toBe(0)
  })
})

describe('markReadInPages', () => {
  it('marks one notification read and lowers the unread total on every page', () => {
    const data = pages(
      page([notification('1'), notification('2')], { unreadTotal: 3 }),
      page([notification('3')], { offset: 2, unreadTotal: 3 }),
    )
    const result = markReadInPages(data, '3')
    expect(result.pages[1].items[0].read).toBe(true)
    expect(result.pages.map((p) => p.unreadTotal)).toEqual([2, 2])
  })

  it('keeps data when the notification is already read or unknown', () => {
    const data = pages(page([notification('1', { read: true })]))
    expect(markReadInPages(data, '1')).toBe(data)
    expect(markReadInPages(data, 'missing')).toBe(data)
  })
})

describe('markAllReadInPages', () => {
  it('marks every notification read', () => {
    const data = pages(page([notification('1'), notification('2', { read: true })], { unreadTotal: 1 }))
    const result = markAllReadInPages(data)
    expect(result.pages[0].items.every((item) => item.read)).toBe(true)
    expect(result.pages[0].unreadTotal).toBe(0)
  })
})

describe('insertNotification', () => {
  it('puts a new notification first and counts it as unread', () => {
    const data = pages(page([notification('1')]), page([notification('2')], { offset: 1, total: 1 }))
    const result = insertNotification(data, notification('3'))
    expect(result.pages[0].items.map((item) => item.id)).toEqual(['3', '1'])
    expect(result.pages[1].items.map((item) => item.id)).toEqual(['2'])
    expect(result.pages.map((p) => p.unreadTotal)).toEqual([2, 2])
    expect(result.pages.map((p) => p.total)).toEqual([2, 2])
  })

  it('does not count a read notification as unread', () => {
    const result = insertNotification(pages(page([])), notification('1', { read: true }))
    expect(result.pages[0].unreadTotal).toBe(0)
  })

  it('ignores a notification that is already shown', () => {
    const data = pages(page([notification('1')]))
    expect(insertNotification(data, notification('1'))).toBe(data)
  })
})
