export const BACKOFF_STEPS_MS = [500, 1000, 2000, 4000, 8000] as const

export const JITTER_RATIO = 0.2

export function backoffDelay(attempt: number, random: () => number = Math.random): number {
  const index = Math.min(Math.max(attempt, 0), BACKOFF_STEPS_MS.length - 1)
  const base = BACKOFF_STEPS_MS[index]
  const factor = 1 - JITTER_RATIO + 2 * JITTER_RATIO * random()
  return Math.round(base * factor)
}
