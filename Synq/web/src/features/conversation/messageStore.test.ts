import { QueryClient } from '@tanstack/react-query'
import { beforeEach, describe, expect, it } from 'vitest'
import { markDeleted, type HistoryData, type Message } from './history'
import { countedReplies, storeMessage, updateStoredMessages } from './messageStore'
import { conversationKeys } from './queries'

const W = 'w-1'
const C = 'c-1'

function message(id: string, seq: number, parentMessageId: string | null = null): Message {
  return {
    id,
    conversationId: C,
    seq,
    kind: 'USER',
    sender: { userId: 'u-1', displayName: 'Ana' },
    text: id,
    attachments: [],
    reactions: [],
    replyCount: 0,
    createdAtUtc: `2026-12-07T10:00:0${seq}Z`,
    editVersion: 0,
    deleted: false,
    parentMessageId,
  }
}

function history(...items: Message[]): HistoryData {
  return { pages: [{ items, hasMore: false }], pageParams: [undefined] }
}

function ids(data: HistoryData | undefined): string[] {
  return (data?.pages ?? []).flatMap((page) => page.items.map((m) => m.id))
}

describe('messageStore', () => {
  let client: QueryClient
  const mainKey = conversationKeys.messages(W, C)
  const threadKey = conversationKeys.thread(W, C, 'root')

  beforeEach(() => {
    client = new QueryClient()
    countedReplies.clear()
    client.setQueryData(mainKey, history(message('root', 1)))
  })

  it('appends top-level messages to the history', () => {
    storeMessage(client, message('m-2', 2))
    expect(ids(client.getQueryData(mainKey))).toEqual(['root', 'm-2'])
  })

  it('puts a reply into its open thread and bumps the root count once', () => {
    client.setQueryData(threadKey, history())
    const reply = message('r-1', 2, 'root')
    storeMessage(client, reply)
    storeMessage(client, reply)
    expect(ids(client.getQueryData(mainKey))).toEqual(['root'])
    expect(ids(client.getQueryData(threadKey))).toEqual(['r-1'])
    const root = client.getQueryData<HistoryData>(mainKey)!.pages[0].items[0]
    expect(root.replyCount).toBe(1)
    expect(root.lastReplyAtUtc).toBe(reply.createdAtUtc)
  })

  it('bumps the root count even when the thread is not open', () => {
    storeMessage(client, message('r-1', 2, 'root'))
    expect(client.getQueryData(threadKey)).toBeUndefined()
    expect(client.getQueryData<HistoryData>(mainKey)!.pages[0].items[0].replyCount).toBe(1)
  })

  it('updates a message in the history and in threads of the same conversation only', () => {
    client.setQueryData(threadKey, history(message('r-1', 2, 'root')))
    const otherKey = conversationKeys.thread(W, 'c-2', 'root')
    client.setQueryData(otherKey, history(message('r-1', 2, 'root')))
    updateStoredMessages(client, C, (data) => markDeleted(data, 'r-1', null))
    updateStoredMessages(client, C, (data) => markDeleted(data, 'root', null))
    expect(client.getQueryData<HistoryData>(threadKey)!.pages[0].items[0].deleted).toBe(true)
    expect(client.getQueryData<HistoryData>(mainKey)!.pages[0].items[0].deleted).toBe(true)
    expect(client.getQueryData<HistoryData>(otherKey)!.pages[0].items[0].deleted).toBe(false)
  })
})
