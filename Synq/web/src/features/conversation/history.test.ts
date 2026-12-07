import { describe, expect, it } from 'vitest'
import { flattenHistory, olderPageParam, type Message, type MessageSlice } from './history'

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
