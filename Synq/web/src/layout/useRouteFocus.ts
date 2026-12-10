import { useEffect, useRef, useSyncExternalStore, type RefObject } from 'react'
import { useLocation } from 'react-router-dom'
import {
  announce,
  currentAnnouncement,
  documentTitle,
  pageHeadingText,
  shouldMoveFocus,
  subscribeAnnouncements,
} from './pageTitle'

export function useRouteFocus(target: RefObject<HTMLElement | null>) {
  const { pathname } = useLocation()
  const previous = useRef<string | null>(null)

  useEffect(() => {
    const move = shouldMoveFocus(previous.current, pathname)
    previous.current = pathname
    if (move) target.current?.focus({ preventScroll: true })
  }, [pathname, target])
}

export function usePageTitle(heading: RefObject<HTMLElement | null>) {
  const last = useRef<string | null>(null)

  useEffect(() => {
    const text = pageHeadingText(heading.current?.textContent ?? '')
    if (text === last.current) return
    last.current = text
    document.title = documentTitle(text)
    announce(text)
  })
}

export function useAnnouncement(): string {
  return useSyncExternalStore(subscribeAnnouncements, currentAnnouncement, () => '')
}
