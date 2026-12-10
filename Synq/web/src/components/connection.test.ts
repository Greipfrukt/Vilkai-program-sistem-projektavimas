import { describe, expect, it } from 'vitest'
import { connectionNotice } from './connection'

describe('connectionNotice', () => {
  it('shows nothing when online', () => {
    expect(connectionNotice({ online: true })).toBeNull()
  })

  it.each(['idle', 'connecting', 'connected', 'ready', 'closed'] as const)(
    'shows nothing while the socket is %s',
    (socket) => {
      expect(connectionNotice({ online: true, socket })).toBeNull()
    },
  )

  it('warns when the browser is offline', () => {
    expect(connectionNotice({ online: false })?.kind).toBe('offline')
  })

  it('prefers offline over a reconnecting socket', () => {
    expect(connectionNotice({ online: false, socket: 'reconnecting' })?.kind).toBe('offline')
  })

  it('shows reconnecting while the socket reconnects', () => {
    expect(connectionNotice({ online: true, socket: 'reconnecting' })?.kind).toBe('reconnecting')
  })
})
