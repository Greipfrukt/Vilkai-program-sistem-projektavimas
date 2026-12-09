import { describe, expect, it } from 'vitest'
import { isSearchShortcut, type ShortcutEvent } from './shortcut'

function key(value: string, extra: Partial<ShortcutEvent> = {}): ShortcutEvent {
  return { key: value, ctrlKey: false, metaKey: false, altKey: false, shiftKey: false, target: null, ...extra }
}

const input = { tagName: 'INPUT', isContentEditable: false } as unknown as EventTarget
const editable = { tagName: 'DIV', isContentEditable: true } as unknown as EventTarget
const button = { tagName: 'BUTTON', isContentEditable: false } as unknown as EventTarget

describe('isSearchShortcut', () => {
  it('opens search with Ctrl+K or Cmd+K, even while typing', () => {
    expect(isSearchShortcut(key('k', { ctrlKey: true }))).toBe(true)
    expect(isSearchShortcut(key('K', { metaKey: true }))).toBe(true)
    expect(isSearchShortcut(key('k', { ctrlKey: true, target: input }))).toBe(true)
  })

  it('ignores K with other modifiers or none', () => {
    expect(isSearchShortcut(key('k'))).toBe(false)
    expect(isSearchShortcut(key('k', { ctrlKey: true, shiftKey: true }))).toBe(false)
    expect(isSearchShortcut(key('k', { ctrlKey: true, altKey: true }))).toBe(false)
  })

  it('opens search with / outside text fields', () => {
    expect(isSearchShortcut(key('/'))).toBe(true)
    expect(isSearchShortcut(key('/', { target: button }))).toBe(true)
  })

  it('lets / be typed into text fields', () => {
    expect(isSearchShortcut(key('/', { target: input }))).toBe(false)
    expect(isSearchShortcut(key('/', { target: editable }))).toBe(false)
    expect(isSearchShortcut(key('/', { ctrlKey: true }))).toBe(false)
  })
})
