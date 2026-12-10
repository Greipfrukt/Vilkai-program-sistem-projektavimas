import type { InfiniteData } from '@tanstack/react-query'
import type { Schemas } from '../../api/client'

export type Message = Schemas['Message']
export type MessageSlice = Schemas['MessageSlice']
export type HistoryData = InfiniteData<MessageSlice, number | undefined>

export const HISTORY_PAGE_SIZE = 50
export const MESSAGE_MAX_LENGTH = 4000

export function olderPageParam(oldestPage: MessageSlice): number | undefined {
  if (!oldestPage.hasMore || oldestPage.items.length === 0) {
    return undefined
  }
  const oldestSeq = oldestPage.items[0].seq
  return oldestSeq > 1 ? oldestSeq : undefined
}

export function flattenHistory(pages: MessageSlice[]): Message[] {
  return pages.flatMap((page) => page.items)
}

export function appendMessage(data: HistoryData | undefined, message: Message): HistoryData | undefined {
  if (!data || data.pages.length === 0) {
    return data
  }
  if (data.pages.some((page) => page.items.some((m) => m.id === message.id))) {
    return data
  }
  const pages = [...data.pages]
  const newest = pages[pages.length - 1]
  const items = [...newest.items, message].sort((a, b) => a.seq - b.seq)
  pages[pages.length - 1] = { ...newest, items }
  return { ...data, pages }
}

export function newestSeq(data: HistoryData | undefined): number | undefined {
  if (!data) {
    return undefined
  }
  let newest = 0
  for (const page of data.pages) {
    for (const message of page.items) {
      newest = Math.max(newest, message.seq)
    }
  }
  return newest
}

function mapMessage(
  data: HistoryData | undefined,
  messageId: string,
  update: (message: Message) => Message,
): HistoryData | undefined {
  if (!data) {
    return data
  }
  let changed = false
  const pages = data.pages.map((page) => {
    const index = page.items.findIndex((m) => m.id === messageId)
    if (index === -1) {
      return page
    }
    const next = update(page.items[index])
    if (next === page.items[index]) {
      return page
    }
    changed = true
    const items = [...page.items]
    items[index] = next
    return { ...page, items }
  })
  return changed ? { ...data, pages } : data
}

export function replaceMessage(data: HistoryData | undefined, message: Message): HistoryData | undefined {
  return mapMessage(data, message.id, (current) => (message.editVersion > current.editVersion ? message : current))
}

export function markDeleted(
  data: HistoryData | undefined,
  messageId: string,
  deletedBy: Message['deletedBy'],
): HistoryData | undefined {
  return mapMessage(data, messageId, (current) =>
    current.deleted ? current : { ...current, deleted: true, deletedBy, text: null, attachments: [] },
  )
}

export function messageTextLength(text: string): number {
  return text.trim().length
}

export function canSendText(text: string): boolean {
  const length = messageTextLength(text)
  return length >= 1 && length <= MESSAGE_MAX_LENGTH
}

export function setReactions(
  data: HistoryData | undefined,
  messageId: string,
  reactions: Message['reactions'],
): HistoryData | undefined {
  return mapMessage(data, messageId, (current) => (current.deleted ? current : { ...current, reactions }))
}
