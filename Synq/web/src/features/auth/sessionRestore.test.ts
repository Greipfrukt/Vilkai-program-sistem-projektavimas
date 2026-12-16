import { describe, expect, it } from 'vitest'
import { ApiError } from '../../api/client'
import { stateAfterFailedRestore } from './sessionRestore'

describe('stateAfterFailedRestore', () => {
  it.each([0, 429, 500, 503])('keeps the session question open on status %i', (status) => {
    expect(stateAfterFailedRestore(new ApiError(status)).status).toBe('unreachable')
  })

  it.each([401, 403, 404])('treats status %i as signed out', (status) => {
    expect(stateAfterFailedRestore(new ApiError(status)).status).toBe('anonymous')
  })

  it('treats an unknown error as signed out', () => {
    expect(stateAfterFailedRestore(new Error('boom')).status).toBe('anonymous')
  })
})
