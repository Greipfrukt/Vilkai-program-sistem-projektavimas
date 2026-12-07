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

export function messageTextLength(text: string): number {
  return text.trim().length
}

export function canSendText(text: string): boolean {
  const length = messageTextLength(text)
  return length >= 1 && length <= MESSAGE_MAX_LENGTH
}
