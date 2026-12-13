import { describe, expect, it } from 'vitest'
import { connectionNotice } from './connection'

describe('connectionNotice', () => {
  it('shows nothing while online and connected', () => {
    expect(connectionNotice({ online: true, connectionLost: false })).toBeNull()
  })

  it('warns when the browser is offline', () => {
    expect(connectionNotice({ online: false, connectionLost: false })?.kind).toBe('offline')
  })

  it('prefers offline over a lost socket', () => {
    expect(connectionNotice({ online: false, connectionLost: true })?.kind).toBe('offline')
  })

  it('shows reconnecting while the socket reconnects', () => {
    expect(connectionNotice({ online: true, connectionLost: true })?.kind).toBe('reconnecting')
  })
})
