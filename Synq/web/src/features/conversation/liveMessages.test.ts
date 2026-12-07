import { describe, expect, it } from 'vitest'
import type { Message, MessageSlice } from './history'
import { LiveMessages } from './liveMessages'

const C = 'c-1'

function message(seq: number, parentMessageId: string | null = null): Message {
  return {
    id: `m-${seq}`,
    conversationId: C,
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
    parentMessageId,
  }
}

function setup(options: { loaded?: number; server?: Message[]; pageSize?: number; failFetch?: boolean } = {}) {
  const shown: number[] = []
  const fetches: number[] = []
  const server = options.server ?? []
  const pageSize = options.pageSize ?? 100
  let loaded = options.loaded
  const live = new LiveMessages({
    newestSeq: () => loaded,
    show: (m) => {
      shown.push(m.seq)
      loaded = Math.max(loaded ?? 0, m.seq)
    },
    fetchAfter: async (_conversationId, afterSeq): Promise<MessageSlice> => {
      fetches.push(afterSeq)
      if (options.failFetch) throw new Error('offline')
      const rest = server.filter((m) => m.seq > afterSeq)
      return { items: rest.slice(0, pageSize), hasMore: rest.length > pageSize }
    },
  })
  return { live, shown, fetches }
}

const settle = () => new Promise((resolve) => setTimeout(resolve, 0))

describe('LiveMessages', () => {
  it('ignores conversations whose history is not loaded', () => {
    const { live, shown } = setup({ loaded: undefined })
    live.created(message(1))
    expect(shown).toEqual([])
  })

  it('shows the next message right away', () => {
    const { live, shown, fetches } = setup({ loaded: 5 })
    live.created(message(6))
    expect(shown).toEqual([6])
    expect(fetches).toEqual([])
  })

  it('ignores a message it already has', () => {
    const { live, shown } = setup({ loaded: 5 })
    live.created(message(5))
    live.created(message(3))
    expect(shown).toEqual([])
  })

  it('fetches the gap and shows everything in order', async () => {
    const server = [6, 7, 8].map((s) => message(s))
    const { live, shown, fetches } = setup({ loaded: 5, server })
    live.created(message(8))
    await settle()
    expect(fetches).toEqual([5])
    expect(shown).toEqual([6, 7, 8])
  })

  it('shows messages buffered during catch-up once and in order', async () => {
    const server = [6, 7].map((s) => message(s))
    const { live, shown, fetches } = setup({ loaded: 5, server })
    live.created(message(8))
    live.created(message(9))
    await settle()
    expect(fetches).toEqual([5])
    expect(shown).toEqual([6, 7, 8, 9])
  })

  it('follows hasMore across several pages', async () => {
    const server = [6, 7, 8, 9, 10].map((s) => message(s))
    const { live, shown, fetches } = setup({ loaded: 5, server, pageSize: 2 })
    live.created(message(10))
    await settle()
    expect(fetches).toEqual([5, 7, 9])
    expect(shown).toEqual([6, 7, 8, 9, 10])
  })

  it('counts thread replies for seq but keeps them out of the list', async () => {
    const server = [message(6), message(7, 'm-2'), message(8)]
    const { live, shown } = setup({ loaded: 5, server })
    live.created(message(8))
    await settle()
    expect(shown).toEqual([6, 8])
    live.created(message(9, 'm-2'))
    live.created(message(10))
    expect(shown).toEqual([6, 8, 10])
  })

  it('keeps the buffer when catch-up fails and tries again on the next gap', async () => {
    const { live, shown, fetches } = setup({ loaded: 5, failFetch: true })
    live.created(message(8))
    await settle()
    expect(shown).toEqual([])
    live.created(message(9))
    await settle()
    expect(fetches).toEqual([5, 5])
  })

  it('catches up from the newest loaded message after a reconnect', async () => {
    const server = [4, 5, 6, 7].map((s) => message(s))
    const { live, shown, fetches } = setup({ loaded: 5, server })
    await live.catchUp(C)
    expect(fetches).toEqual([5])
    expect(shown).toEqual([6, 7])
  })

  it('skips catch-up for a conversation that is not loaded', async () => {
    const { live, fetches } = setup({ loaded: undefined })
    await live.catchUp(C)
    expect(fetches).toEqual([])
  })

  it('does nothing new when nothing was missed', async () => {
    const { live, shown, fetches } = setup({ loaded: 5, server: [message(5)] })
    await live.catchUp(C)
    expect(fetches).toEqual([5])
    expect(shown).toEqual([])
  })
})
