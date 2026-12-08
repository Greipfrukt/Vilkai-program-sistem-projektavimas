import type { HistoryData, Message, MessageSlice } from './history'

export type ThreadData = HistoryData

export function newerPageParam(newestPage: MessageSlice, afterSeq: number): number | undefined {
  if (!newestPage.hasMore || newestPage.items.length === 0) {
    return undefined
  }
  const newestSeq = newestPage.items[newestPage.items.length - 1].seq
  return newestSeq > afterSeq ? newestSeq : undefined
}

export function bumpReplyCount(data: HistoryData | undefined, reply: Message): HistoryData | undefined {
  if (!data || !reply.parentMessageId) {
    return data
  }
  let changed = false
  const pages = data.pages.map((page) => {
    const index = page.items.findIndex((m) => m.id === reply.parentMessageId)
    if (index === -1) {
      return page
    }
    const root = page.items[index]
    const lastReplyAtUtc =
      root.lastReplyAtUtc && root.lastReplyAtUtc > reply.createdAtUtc ? root.lastReplyAtUtc : reply.createdAtUtc
    changed = true
    const items = [...page.items]
    items[index] = { ...root, replyCount: root.replyCount + 1, lastReplyAtUtc }
    return { ...page, items }
  })
  return changed ? { ...data, pages } : data
}

export class CountedReplies {
  private readonly ids = new Set<string>()

  markKnown(replies: Message[]): void {
    for (const reply of replies) {
      this.ids.add(reply.id)
    }
  }

  isNew(reply: Message): boolean {
    if (this.ids.has(reply.id)) {
      return false
    }
    this.ids.add(reply.id)
    return true
  }

  clear(): void {
    this.ids.clear()
  }
}
