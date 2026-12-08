import { describe, expect, it } from 'vitest'
import { isAtBottom, scrollTopAfterUpdate, type ScrollSnapshot } from './chatScroll'

describe('isAtBottom', () => {
  it('is true at the very bottom', () => {
    expect(isAtBottom(1000, 600, 400)).toBe(true)
  })

  it('is true within 80 px of the bottom', () => {
    expect(isAtBottom(1000, 520, 400)).toBe(true)
  })

  it('is false further up', () => {
    expect(isAtBottom(1000, 519, 400)).toBe(false)
  })
})

describe('scrollTopAfterUpdate', () => {
  const snapshot = (over: Partial<ScrollSnapshot>): ScrollSnapshot => ({
    firstKey: 'm-10',
    distanceFromBottom: 700,
    atBottom: false,
    ...over,
  })

  it('jumps to the bottom on the first load', () => {
    expect(scrollTopAfterUpdate(snapshot({ firstKey: undefined, atBottom: true }), 'm-10', 2000)).toBe(2000)
  })

  it('keeps the same message in view when older messages are added on top', () => {
    expect(scrollTopAfterUpdate(snapshot({ distanceFromBottom: 700 }), 'm-1', 3000)).toBe(2300)
  })

  it('follows new messages when the reader is at the bottom', () => {
    expect(scrollTopAfterUpdate(snapshot({ atBottom: true }), 'm-10', 2500)).toBe(2500)
  })

  it('does not move when the reader has scrolled up and nothing was added on top', () => {
    expect(scrollTopAfterUpdate(snapshot({ atBottom: false }), 'm-10', 2500)).toBeNull()
  })
})
