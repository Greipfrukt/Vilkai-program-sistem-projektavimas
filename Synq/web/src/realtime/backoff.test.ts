import { describe, expect, it } from 'vitest'
import { backoffDelay, BACKOFF_STEPS_MS } from './backoff'

const middle = () => 0.5
const lowest = () => 0
const highest = () => 1

describe('backoffDelay', () => {
  it.each([
    [0, 500],
    [1, 1000],
    [2, 2000],
    [3, 4000],
    [4, 8000],
  ])('attempt %i waits %i ms without jitter', (attempt, ms) => {
    expect(backoffDelay(attempt, middle)).toBe(ms)
  })

  it('stays at 8 s after the last step', () => {
    expect(backoffDelay(5, middle)).toBe(8000)
    expect(backoffDelay(50, middle)).toBe(8000)
  })

  it('treats a negative attempt as the first one', () => {
    expect(backoffDelay(-1, middle)).toBe(500)
  })

  it('applies -20 % jitter at the lowest random value', () => {
    expect(backoffDelay(0, lowest)).toBe(400)
    expect(backoffDelay(4, lowest)).toBe(6400)
  })

  it('applies +20 % jitter at the highest random value', () => {
    expect(backoffDelay(0, highest)).toBe(600)
    expect(backoffDelay(4, highest)).toBe(9600)
  })

  it('stays within ±20 % with real randomness', () => {
    for (let attempt = 0; attempt < BACKOFF_STEPS_MS.length; attempt++) {
      const base = BACKOFF_STEPS_MS[attempt]
      for (let i = 0; i < 100; i++) {
        const ms = backoffDelay(attempt)
        expect(ms).toBeGreaterThanOrEqual(base * 0.8)
        expect(ms).toBeLessThanOrEqual(base * 1.2)
      }
    }
  })
})
