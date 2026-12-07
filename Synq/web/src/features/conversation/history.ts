import type { Schemas } from '../../api/client'

export type Message = Schemas['Message']
export type MessageSlice = Schemas['MessageSlice']

export const HISTORY_PAGE_SIZE = 50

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
