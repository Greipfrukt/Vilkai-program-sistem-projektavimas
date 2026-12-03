import { describe, expect, it } from 'vitest'
import { parseServerFrame } from './frames'

describe('parseServerFrame', () => {
  it('parses a valid frame', () => {
    const data = JSON.stringify({ type: 'heartbeat.ack', payload: { serverTimeUtc: '2026-12-03T10:00:00Z' } })
    expect(parseServerFrame(data)).toEqual({ type: 'heartbeat.ack', payload: { serverTimeUtc: '2026-12-03T10:00:00Z' } })
  })

  it.each([
    ['not json'],
    ['null'],
    ['"text"'],
    [JSON.stringify({ payload: {} })],
    [JSON.stringify({ type: 'heartbeat.ack' })],
    [JSON.stringify({ type: 'heartbeat.ack', payload: null })],
  ])('returns null for %s', (data) => {
    expect(parseServerFrame(data)).toBeNull()
  })
})
