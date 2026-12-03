import { describe, expect, it } from 'vitest'
import { CloseCode, closeAction, RATE_LIMIT_RECONNECT_MS } from './closeCodes'

describe('closeAction', () => {
  it('does not reconnect after a normal close', () => {
    expect(closeAction(CloseCode.Normal)).toEqual({ kind: 'stop' })
  })

  it.each([CloseCode.GoingAway, CloseCode.ServiceRestart])('reconnects immediately on instance restart (%i)', (code) => {
    expect(closeAction(code)).toEqual({ kind: 'reconnect-now' })
  })

  it('sends the user to sign in when the session is invalid', () => {
    expect(closeAction(CloseCode.SessionInvalid)).toEqual({ kind: 'sign-in' })
  })

  it('asks to select another workspace when access is revoked', () => {
    expect(closeAction(CloseCode.WorkspaceAccessRevoked)).toEqual({ kind: 'select-workspace' })
  })

  it('waits 10 s after being rate limited', () => {
    expect(closeAction(CloseCode.RateLimited)).toEqual({ kind: 'reconnect-after', ms: RATE_LIMIT_RECONNECT_MS })
    expect(RATE_LIMIT_RECONNECT_MS).toBe(10_000)
  })

  it.each([CloseCode.HeartbeatTimeout, CloseCode.Abnormal, 1011, 4999])('uses backoff for code %i', (code) => {
    expect(closeAction(code)).toEqual({ kind: 'backoff' })
  })
})
