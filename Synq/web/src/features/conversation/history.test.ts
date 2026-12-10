import { describe, expect, it } from 'vitest'
import {
  appendMessage,
  canSendText,
  flattenHistory,
  markDeleted,
  messageTextLength,
  newestSeq,
  olderPageParam,
  replaceMessage,
  setReactions,
  type HistoryData,
  type Message,
  type MessageSlice,
} from './history'

function message(seq: number): Message {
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
    createdAtUtc: '2026-12-07T10:00:00Z',
    editVersion: 0,
    deleted: false,
  }
}

function slice(seqs: number[], hasMore: boolean): MessageSlice {
  return { items: seqs.map(message), hasMore }
}

describe('olderPageParam', () => {
  it('asks for messages before the oldest loaded seq', () => {
    expect(olderPageParam(slice([51, 52, 53], true))).toBe(51)
  })

  it('stops when the server has nothing older', () => {
    expect(olderPageParam(slice([1, 2, 3], false))).toBeUndefined()
  })

  it('stops at seq 1 even if hasMore is true', () => {
    expect(olderPageParam(slice([1, 2], true))).toBeUndefined()
  })

  it('stops on an empty page', () => {
    expect(olderPageParam(slice([], true))).toBeUndefined()
  })
})

describe('flattenHistory', () => {
  it('joins pages from oldest to newest', () => {
    const pages = [slice([1, 2], false), slice([3, 4], true)]
    expect(flattenHistory(pages).map((m) => m.seq)).toEqual([1, 2, 3, 4])
  })

  it('returns an empty list for no pages', () => {
    expect(flattenHistory([])).toEqual([])
  })
})

describe('appendMessage', () => {
  const data = (pages: MessageSlice[]): HistoryData => ({ pages, pageParams: pages.map(() => undefined) })
  const seqs = (d: HistoryData | undefined) => d?.pages.map((p) => p.items.map((m) => m.seq))

  it('adds the message to the newest page', () => {
    const before = data([slice([1, 2], false), slice([3, 4], true)])
    expect(seqs(appendMessage(before, message(5)))).toEqual([[1, 2], [3, 4, 5]])
  })

  it('keeps the newest page ordered by seq', () => {
    const before = data([slice([3, 5], false)])
    expect(seqs(appendMessage(before, message(4)))).toEqual([[3, 4, 5]])
  })

  it('returns the same data when the message is already there', () => {
    const before = data([slice([1, 2], false)])
    expect(appendMessage(before, message(2))).toBe(before)
  })

  it('does not change the original data', () => {
    const before = data([slice([1], false)])
    appendMessage(before, message(2))
    expect(seqs(before)).toEqual([[1]])
  })

  it('leaves history that is not loaded yet alone', () => {
    expect(appendMessage(undefined, message(1))).toBeUndefined()
  })
})

describe('message text', () => {
  it('counts characters after trimming', () => {
    expect(messageTextLength('  hi  ')).toBe(2)
  })

  it.each([
    ['', false],
    ['   \n ', false],
    ['hi', true],
    ['x'.repeat(4000), true],
    ['x'.repeat(4001), false],
    [`  ${'x'.repeat(4000)}  `, true],
  ])('canSendText(%j) is %s', (text, expected) => {
    expect(canSendText(text)).toBe(expected)
  })
})

describe('newestSeq', () => {
  const data = (pages: MessageSlice[]): HistoryData => ({ pages, pageParams: pages.map(() => undefined) })

  it('is undefined when the history is not loaded', () => {
    expect(newestSeq(undefined)).toBeUndefined()
  })

  it('is 0 for an empty conversation', () => {
    expect(newestSeq(data([slice([], false)]))).toBe(0)
  })

  it('is the highest seq across pages', () => {
    expect(newestSeq(data([slice([1, 2], false), slice([3, 7], true)]))).toBe(7)
  })
})

describe('replaceMessage', () => {
  const data = (pages: MessageSlice[]): HistoryData => ({ pages, pageParams: pages.map(() => undefined) })

  it('replaces a message with a newer edit', () => {
    const before = data([slice([1, 2], false)])
    const edited = { ...message(2), text: 'edited', editVersion: 1 }
    expect(replaceMessage(before, edited)?.pages[0].items[1].text).toBe('edited')
  })

  it('ignores an older or equal edit', () => {
    const before = data([slice([1, 2], false)])
    expect(replaceMessage(before, { ...message(2), text: 'old' })).toBe(before)
  })

  it('ignores a message that is not loaded', () => {
    const before = data([slice([1], false)])
    expect(replaceMessage(before, { ...message(9), editVersion: 3 })).toBe(before)
  })
})

describe('markDeleted', () => {
  const data = (pages: MessageSlice[]): HistoryData => ({ pages, pageParams: pages.map(() => undefined) })

  it('turns the message into a tombstone', () => {
    const after = markDeleted(data([slice([1, 2], false)]), 'm-2', 'MODERATOR')
    expect(after?.pages[0].items[1]).toMatchObject({ deleted: true, deletedBy: 'MODERATOR', text: null })
  })

  it('does nothing for an already deleted message', () => {
    const before = markDeleted(data([slice([1], false)]), 'm-1', 'AUTHOR')
    expect(markDeleted(before, 'm-1', 'AUTHOR')).toBe(before)
  })
})

describe('setReactions', () => {
  const data = (pages: MessageSlice[]): HistoryData => ({ pages, pageParams: pages.map(() => undefined) })
  const fire = [{ emoji: 'fire', count: 1, reactedByMe: true }]

  it('replaces the reactions of one message', () => {
    const after = setReactions(data([slice([1, 2], false)]), 'm-2', fire)
    expect(after?.pages[0].items[1].reactions).toEqual(fire)
    expect(after?.pages[0].items[0].reactions).toEqual([])
  })

  it('leaves deleted messages without reactions', () => {
    const deleted = markDeleted(data([slice([1], false)]), 'm-1', 'AUTHOR')
    expect(setReactions(deleted, 'm-1', fire)).toBe(deleted)
  })
})
