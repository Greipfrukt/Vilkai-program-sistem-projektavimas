export const APP_NAME = 'Synq'

export function pageHeadingText(raw: string): string {
  return raw.replace(/\s+/g, ' ').split(' · ')[0].trim()
}

export function documentTitle(heading: string): string {
  return heading && heading !== APP_NAME ? `${heading} – ${APP_NAME}` : APP_NAME
}

export function shouldMoveFocus(previousPath: string | null, nextPath: string): boolean {
  return previousPath !== null && previousPath !== nextPath
}

type Listener = () => void

let announcement = ''
const listeners = new Set<Listener>()

export function announce(text: string) {
  announcement = text
  listeners.forEach((listener) => listener())
}

export function currentAnnouncement(): string {
  return announcement
}

export function subscribeAnnouncements(listener: Listener): () => void {
  listeners.add(listener)
  return () => {
    listeners.delete(listener)
  }
}
