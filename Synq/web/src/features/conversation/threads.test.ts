import { describe, expect, it } from 'vitest'
import type { HistoryData, Message, MessageSlice } from './history'
import { bumpReplyCount, CountedReplies, newerPageParam } from './threads'

function message(seq: number, overrides: Partial<Message> = {}): Message {
  return {
    id: `m-${seq}`,
    conversationId: 'c-1',
    seq,
    kind: 'USER',
    sender: { userId: 'u-1', displayName: 'Ana' },
    text: `message ${seq}`,
    attachments: [],
    reactions: [],
    replyCount: 0,
    createdAtUtc: '2026-12-08T10:00:00Z',
    editVersion: 0,
    deleted: false,
    ...overrides,
  }
}

const data = (items: Message[]): HistoryData => ({ pages: [{ items, hasMore: false }], pageParams: [undefined] })

describe('newerPageParam', () => {
  it('continues after the newest loaded reply', () => {
    const page: MessageSlice = { items: [message(4), message(9)], hasMore: true }
    expect(newerPageParam(page, 0)).toBe(9)
  })

  it('stops when there is nothing more', () => {
    expect(newerPageParam({ items: [message(4)], hasMore: false }, 0)).toBeUndefined()
    expect(newerPageParam({ items: [], hasMore: true }, 0)).toBeUndefined()
  })

  it('stops when the server does not move forward', () => {
    expect(newerPageParam({ items: [message(1)], hasMore: true }, 1)).toBeUndefined()
  })
})

describe('bumpReplyCount', () => {
  const reply = message(5, { parentMessageId: 'm-1', createdAtUtc: '2026-12-08T11:00:00Z' })

  it('counts the reply on its root and remembers when it came', () => {
    const after = bumpReplyCount(data([message(1, { replyCount: 2 }), message(2)]), reply)
    expect(after?.pages[0].items[0]).toMatchObject({ replyCount: 3, lastReplyAtUtc: '2026-12-08T11:00:00Z' })
    expect(after?.pages[0].items[1].replyCount).toBe(0)
  })

  it('keeps a later lastReplyAtUtc', () => {
    const root = message(1, { replyCount: 1, lastReplyAtUtc: '2026-12-08T12:00:00Z' })
    expect(bumpReplyCount(data([root]), reply)?.pages[0].items[0].lastReplyAtUtc).toBe('2026-12-08T12:00:00Z')
  })

  it('leaves the history alone when the root is not loaded or the message is top level', () => {
    const before = data([message(2)])
    expect(bumpReplyCount(before, reply)).toBe(before)
    expect(bumpReplyCount(before, message(6))).toBe(before)
  })
})

describe('CountedReplies', () => {
  it('reports each reply as new only once', () => {
    const counted = new CountedReplies()
    expect(counted.isNew(message(5))).toBe(true)
    expect(counted.isNew(message(5))).toBe(false)
  })

  it('does not count replies that came with the loaded thread', () => {
    const counted = new CountedReplies()
    counted.markKnown([message(5), message(6)])
    expect(counted.isNew(message(6))).toBe(false)
    expect(counted.isNew(message(7))).toBe(true)
  })
})
