import { describe, expect, it } from 'vitest'
import {
  applyNewMessage,
  applyReadState,
  hasConversation,
  readCursorTarget,
  unreadBadge,
  type Conversation,
  type ConversationPage,
} from './conversations'
import type { Message } from './history'

const ME = 'me'
const OTHER = 'other'

function conversation(id: string, over: Partial<Conversation> = {}): Conversation {
  return {
    id,
    workspaceId: 'w-1',
    type: 'DIRECT',
    name: id,
    latestSeq: 5,
    lastReadSeq: 5,
    unreadCount: 0,
    mentionCount: 0,
    createdAtUtc: '2026-12-01T10:00:00Z',
    ...over,
  }
}

function page(...items: Conversation[]): ConversationPage {
  return { items, total: items.length, offset: 0, limit: 100 }
}

function message(conversationId: string, seq: number, sender = OTHER, mentionedUserIds: string[] = []): Message {
  return {
    id: `m-${seq}`,
    conversationId,
    seq,
    kind: 'USER',
    sender: { userId: sender, displayName: sender },
    text: 'hi',
    mentionedUserIds,
    attachments: [],
    reactions: [],
    replyCount: 0,
    createdAtUtc: '2026-12-07T12:00:00Z',
    editVersion: 0,
    deleted: false,
  }
}

describe('applyNewMessage', () => {
  it('counts a message from someone else as unread and moves the conversation to the top', () => {
    const after = applyNewMessage(page(conversation('a'), conversation('b')), message('b', 6), ME, false)
    expect(after?.items.map((c) => c.id)).toEqual(['b', 'a'])
    expect(after?.items[0]).toMatchObject({ latestSeq: 6, unreadCount: 1, mentionCount: 0 })
  })

  it('counts a mention of me', () => {
    const after = applyNewMessage(page(conversation('a')), message('a', 6, OTHER, [ME]), ME, false)
    expect(after?.items[0]).toMatchObject({ unreadCount: 1, mentionCount: 1 })
  })

  it('does not count my own message', () => {
    const after = applyNewMessage(page(conversation('a')), message('a', 6, ME), ME, false)
    expect(after?.items[0]).toMatchObject({ latestSeq: 6, unreadCount: 0 })
  })

  it('does not count a message in the open conversation', () => {
    const after = applyNewMessage(page(conversation('a')), message('a', 6, OTHER, [ME]), ME, true)
    expect(after?.items[0]).toMatchObject({ latestSeq: 6, unreadCount: 0, mentionCount: 0 })
  })

  it('ignores a message it already counted', () => {
    const before = page(conversation('a'))
    expect(applyNewMessage(before, message('a', 5), ME, false)).toBe(before)
  })

  it('ignores an unknown conversation', () => {
    const before = page(conversation('a'))
    expect(applyNewMessage(before, message('x', 9), ME, false)).toBe(before)
  })
})

describe('applyReadState', () => {
  it('clears unread and mentions when everything is read', () => {
    const before = page(conversation('a', { latestSeq: 8, unreadCount: 3, mentionCount: 1 }))
    const after = applyReadState(before, { conversationId: 'a', lastReadSeq: 8, latestSeq: 8, unreadCount: 0 })
    expect(after?.items[0]).toMatchObject({ lastReadSeq: 8, unreadCount: 0, mentionCount: 0 })
  })

  it('keeps mentions while some messages are still unread', () => {
    const before = page(conversation('a', { latestSeq: 8, unreadCount: 3, mentionCount: 1 }))
    const after = applyReadState(before, { conversationId: 'a', lastReadSeq: 6, latestSeq: 8, unreadCount: 2 })
    expect(after?.items[0]).toMatchObject({ lastReadSeq: 6, unreadCount: 2, mentionCount: 1 })
  })

  it('ignores an older read position', () => {
    const before = page(conversation('a', { lastReadSeq: 7 }))
    expect(applyReadState(before, { conversationId: 'a', lastReadSeq: 6, latestSeq: 8, unreadCount: 2 })).toBe(before)
  })
})

describe('unreadBadge', () => {
  it.each([
    [{}, null],
    [{ unreadCount: 3 }, '3'],
    [{ unreadCount: 120 }, '99+'],
    [{ unreadCount: 3, mentionCount: 2 }, '@2'],
  ])('%j → %s', (over, expected) => {
    expect(unreadBadge(conversation('a', over))).toBe(expected)
  })

  it('is null without a conversation', () => {
    expect(unreadBadge(undefined)).toBeNull()
  })
})

describe('hasConversation', () => {
  it('finds a conversation by id', () => {
    expect(hasConversation(page(conversation('a')), 'a')).toBe(true)
    expect(hasConversation(page(conversation('a')), 'b')).toBe(false)
    expect(hasConversation(undefined, 'a')).toBe(false)
  })
})

describe('readCursorTarget', () => {
  it('reads up to the newest known message', () => {
    expect(readCursorTarget(7, conversation('a', { latestSeq: 9, lastReadSeq: 5 }))).toBe(9)
    expect(readCursorTarget(10, conversation('a', { latestSeq: 9, lastReadSeq: 5 }))).toBe(10)
  })

  it('is null when everything is already read', () => {
    expect(readCursorTarget(5, conversation('a', { latestSeq: 5, lastReadSeq: 5 }))).toBeNull()
  })

  it('works without the conversation in the list', () => {
    expect(readCursorTarget(3, undefined)).toBe(3)
    expect(readCursorTarget(0, undefined)).toBeNull()
    expect(readCursorTarget(undefined, undefined)).toBeNull()
  })
})
