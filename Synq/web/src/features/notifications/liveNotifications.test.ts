import { describe, expect, it, vi } from 'vitest'
import type { ServerFrame } from '../../realtime/frames'
import { handleNotificationFrame, isConversationOpen, type LiveNotificationDeps } from './liveNotifications'
import type { Notification } from './notifications'

function notification(overrides: Partial<Notification> = {}): Notification {
  return {
    id: 'n-1',
    type: 'MENTION',
    workspaceId: 'ws-1',
    conversationId: 'conv-1',
    messageId: 'msg-1',
    actor: { userId: 'user-1', displayName: 'Ana' },
    preview: 'hello',
    read: false,
    createdAtUtc: '2026-12-09T10:00:00Z',
    ...overrides,
  }
}

function deps(open = false): LiveNotificationDeps {
  return { isOpen: vi.fn(() => open), store: vi.fn(), announce: vi.fn() }
}

function created(payload: Notification): ServerFrame {
  return { type: 'notification.created', payload }
}

describe('isConversationOpen', () => {
  it.each(['/w/ws-1/c/conv-1', '/w/ws-1/d/conv-1'])('is true on %s', (pathname) => {
    expect(isConversationOpen(pathname, notification())).toBe(true)
  })

  it.each(['/w/ws-1/notifications', '/w/ws-2/c/conv-1', '/w/ws-1/c/conv-10', '/w/ws-1/c/conv-1/thread'])(
    'is false on %s',
    (pathname) => {
      expect(isConversationOpen(pathname, notification())).toBe(false)
    },
  )
})

describe('handleNotificationFrame', () => {
  it('stores and announces a new notification', () => {
    const d = deps()
    const payload = notification()
    expect(handleNotificationFrame(created(payload), d)).toBe(true)
    expect(d.store).toHaveBeenCalledWith(payload)
    expect(d.announce).toHaveBeenCalledWith(payload)
  })

  it('stores without announcing when the conversation is open', () => {
    const d = deps(true)
    handleNotificationFrame(created(notification()), d)
    expect(d.store).toHaveBeenCalled()
    expect(d.announce).not.toHaveBeenCalled()
  })

  it('does not announce a notification that is already read', () => {
    const d = deps()
    handleNotificationFrame(created(notification({ read: true })), d)
    expect(d.store).toHaveBeenCalled()
    expect(d.announce).not.toHaveBeenCalled()
  })

  it('ignores other frames', () => {
    const d = deps()
    const frame: ServerFrame = { type: 'heartbeat.ack', payload: { serverTimeUtc: '2026-12-09T10:00:00Z' } }
    expect(handleNotificationFrame(frame, d)).toBe(false)
    expect(d.store).not.toHaveBeenCalled()
  })
})
