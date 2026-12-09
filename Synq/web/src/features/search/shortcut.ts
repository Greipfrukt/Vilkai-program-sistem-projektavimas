export const SEARCH_INPUT_ID = 'message-search-input'

export type ShortcutEvent = {
  key: string
  ctrlKey: boolean
  metaKey: boolean
  altKey: boolean
  shiftKey: boolean
  target: EventTarget | null
}

function isTyping(target: EventTarget | null): boolean {
  if (!target || typeof (target as HTMLElement).tagName !== 'string') {
    return false
  }
  const element = target as HTMLElement
  return element.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(element.tagName)
}

export function isSearchShortcut(event: ShortcutEvent): boolean {
  if (event.altKey) {
    return false
  }
  if (event.key.toLowerCase() === 'k' && (event.ctrlKey || event.metaKey) && !event.shiftKey) {
    return true
  }
  return event.key === '/' && !event.ctrlKey && !event.metaKey && !isTyping(event.target)
}
