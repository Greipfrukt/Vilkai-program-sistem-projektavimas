import { useEffect, useLayoutEffect, useRef } from 'react'

export const NEAR_EDGE_PX = 80

export type ScrollSnapshot = {
  firstKey: string | undefined
  distanceFromBottom: number
  atBottom: boolean
}

export function isAtBottom(scrollHeight: number, scrollTop: number, clientHeight: number): boolean {
  return scrollHeight - scrollTop - clientHeight <= NEAR_EDGE_PX
}

export function scrollTopAfterUpdate(
  before: ScrollSnapshot,
  firstKey: string | undefined,
  scrollHeight: number,
): number | null {
  const prepended = before.firstKey !== undefined && firstKey !== before.firstKey
  if (prepended) {
    return scrollHeight - before.distanceFromBottom
  }
  if (before.atBottom) {
    return scrollHeight
  }
  return null
}

export function useChatScroll<T>(items: T[], keyOf: (item: T) => string, onReachTop: () => void) {
  const ref = useRef<HTMLDivElement>(null)
  const snapshot = useRef<ScrollSnapshot>({ firstKey: undefined, distanceFromBottom: 0, atBottom: true })
  const firstKey = items.length > 0 ? keyOf(items[0]) : undefined

  const remember = (el: HTMLDivElement) => {
    snapshot.current = {
      firstKey,
      distanceFromBottom: el.scrollHeight - el.scrollTop,
      atBottom: isAtBottom(el.scrollHeight, el.scrollTop, el.clientHeight),
    }
  }

  useLayoutEffect(() => {
    const el = ref.current
    if (!el) {
      return
    }
    const top = scrollTopAfterUpdate(snapshot.current, firstKey, el.scrollHeight)
    if (top !== null) {
      el.scrollTop = top
    }
    remember(el)
  })

  useEffect(() => {
    const el = ref.current
    if (el && el.scrollHeight <= el.clientHeight) {
      onReachTop()
    }
  })

  const onScroll = () => {
    const el = ref.current
    if (!el) {
      return
    }
    remember(el)
    if (el.scrollTop <= NEAR_EDGE_PX) {
      onReachTop()
    }
  }

  return { ref, onScroll }
}
