import { describe, expect, it, vi } from 'vitest'
import {
  announce,
  currentAnnouncement,
  documentTitle,
  pageHeadingText,
  shouldMoveFocus,
  subscribeAnnouncements,
} from './pageTitle'

describe('pageHeadingText', () => {
  it('collapses whitespace', () => {
    expect(pageHeadingText('  Browse\n   channels ')).toBe('Browse channels')
  })

  it('drops the details after the separator', () => {
    expect(pageHeadingText('# general · 5 participants')).toBe('# general')
  })
})

describe('documentTitle', () => {
  it('adds the app name', () => {
    expect(documentTitle('Members')).toBe('Members – Synq')
  })

  it.each(['', 'Synq'])('uses only the app name for "%s"', (heading) => {
    expect(documentTitle(heading)).toBe('Synq')
  })
})

describe('shouldMoveFocus', () => {
  it('keeps focus on the first render', () => {
    expect(shouldMoveFocus(null, '/w/1')).toBe(false)
  })

  it('keeps focus when the path is the same', () => {
    expect(shouldMoveFocus('/w/1/search', '/w/1/search')).toBe(false)
  })

  it('moves focus when the path changes', () => {
    expect(shouldMoveFocus('/w/1', '/w/1/members')).toBe(true)
  })
})

describe('announce', () => {
  it('stores the text and notifies subscribers until they unsubscribe', () => {
    const listener = vi.fn()
    const unsubscribe = subscribeAnnouncements(listener)
    announce('Members')
    expect(currentAnnouncement()).toBe('Members')
    expect(listener).toHaveBeenCalledTimes(1)
    unsubscribe()
    announce('Channels')
    expect(listener).toHaveBeenCalledTimes(1)
  })
})
