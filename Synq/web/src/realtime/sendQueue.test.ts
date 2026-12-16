import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError, type Schemas } from '../api/client'
import { Outbox, type OutboxEntry } from './outbox'
import { isRetryable, MAX_AUTO_ATTEMPTS, retryDelay, SendQueue } from './sendQueue'

const A = 'conversation-a'

function counterIds() {
  let n = 0
  return () => `id-${++n}`
}

function sent(entry: OutboxEntry): Schemas['Message'] {
  return { id: `m-${entry.request.clientRequestId}`, text: entry.request.text } as Schemas['Message']
}

function setup(send: (entry: OutboxEntry) => Promise<Schemas['Message']>) {
  const outbox = new Outbox(counterIds())
  const delivered: string[] = []
  const queue = new SendQueue({
    outbox,
    send,
    onSent: (_entry, message) => delivered.push(message.text ?? ''),
    random: () => 0.5,
  })
  return { outbox, queue, delivered }
}

const flush = () => vi.advanceTimersByTimeAsync(0)

describe('isRetryable', () => {
  it.each([0, 429, 500, 503])('retries status %i', (status) => {
    expect(isRetryable(new ApiError(status))).toBe(true)
  })

  it.each([400, 401, 403, 404, 422])('does not retry status %i', (status) => {
    expect(isRetryable(new ApiError(status))).toBe(false)
  })

  it('does not retry unknown errors', () => {
    expect(isRetryable(new Error('boom'))).toBe(false)
  })
})

describe('retryDelay', () => {
  it('uses Retry-After when the server sends it', () => {
    expect(retryDelay(new ApiError(429, undefined, 7), 1)).toBe(7000)
  })

  it('uses backoff otherwise', () => {
    expect(retryDelay(new ApiError(503), 1, () => 0.5)).toBe(500)
    expect(retryDelay(new ApiError(503), 2, () => 0.5)).toBe(1000)
  })
})

describe('SendQueue', () => {
  beforeEach(() => {
    vi.useFakeTimers()
  })

  afterEach(() => {
    vi.useRealTimers()
  })

  it('sends entries one by one in order and removes them', async () => {
    const order: string[] = []
    const { outbox, queue, delivered } = setup(async (entry) => {
      order.push(entry.request.text)
      return sent(entry)
    })
    outbox.enqueue(A, { text: 'first' })
    outbox.enqueue(A, { text: 'second' })
    queue.kick()
    await flush()
    expect(order).toEqual(['first', 'second'])
    expect(delivered).toEqual(['first', 'second'])
    expect(outbox.list(A)).toEqual([])
  })

  it('marks an entry failed on a non-retryable error and goes on', async () => {
    const { outbox, queue, delivered } = setup(async (entry) => {
      if (entry.request.text === 'bad') throw new ApiError(422)
      return sent(entry)
    })
    outbox.enqueue(A, { text: 'bad' })
    outbox.enqueue(A, { text: 'good' })
    queue.kick()
    await flush()
    expect(delivered).toEqual(['good'])
    expect(outbox.list(A).map((e) => [e.request.text, e.status])).toEqual([['bad', 'failed']])
  })

  it('retries a network error later with the same clientRequestId', async () => {
    const ids: string[] = []
    let fail = true
    const { outbox, queue, delivered } = setup(async (entry) => {
      ids.push(entry.request.clientRequestId)
      if (fail) {
        fail = false
        throw new ApiError(0)
      }
      return sent(entry)
    })
    outbox.enqueue(A, { text: 'hi' })
    queue.kick()
    await flush()
    expect(outbox.list(A)[0].status).toBe('pending')
    await vi.advanceTimersByTimeAsync(499)
    expect(delivered).toEqual([])
    await vi.advanceTimersByTimeAsync(1)
    expect(delivered).toEqual(['hi'])
    expect(ids).toEqual(['id-1', 'id-1'])
  })

  it(`gives up after ${MAX_AUTO_ATTEMPTS} attempts and waits for the user`, async () => {
    let calls = 0
    const { outbox, queue } = setup(async () => {
      calls++
      throw new ApiError(503)
    })
    outbox.enqueue(A, { text: 'hi' })
    queue.kick()
    await vi.advanceTimersByTimeAsync(60_000)
    expect(calls).toBe(MAX_AUTO_ATTEMPTS)
    expect(outbox.list(A)[0].status).toBe('failed')
  })

  it('keeps trying while offline and sends in order once the connection is back', async () => {
    let offline = true
    const { outbox, queue, delivered } = setup(async (entry) => {
      if (offline) throw new ApiError(0)
      return sent(entry)
    })
    outbox.enqueue(A, { text: 'first' })
    outbox.enqueue(A, { text: 'second' })
    queue.kick()
    await vi.advanceTimersByTimeAsync(120_000)
    expect(outbox.list(A).map((e) => e.status)).toEqual(['pending', 'pending'])
    expect(outbox.list(A)[0].waiting).toBe(true)
    offline = false
    queue.kick()
    await flush()
    expect(delivered).toEqual(['first', 'second'])
    expect(vi.getTimerCount()).toBe(0)
  })

  it('still allows every server attempt after being offline', async () => {
    let calls = 0
    const { outbox, queue } = setup(async () => {
      calls++
      throw new ApiError(calls <= 5 ? 0 : 503)
    })
    outbox.enqueue(A, { text: 'hi' })
    queue.kick()
    await vi.advanceTimersByTimeAsync(120_000)
    expect(calls).toBe(5 + MAX_AUTO_ATTEMPTS)
    expect(outbox.list(A)[0]).toMatchObject({ status: 'failed', waiting: false })
  })

  it('keeps later messages waiting while an earlier one is being retried', async () => {
    let fail = true
    const { outbox, queue, delivered } = setup(async (entry) => {
      if (fail && entry.request.text === 'first') {
        fail = false
        throw new ApiError(0)
      }
      return sent(entry)
    })
    outbox.enqueue(A, { text: 'first' })
    outbox.enqueue(A, { text: 'second' })
    queue.kick()
    await flush()
    expect(delivered).toEqual([])
    await vi.advanceTimersByTimeAsync(500)
    expect(delivered).toEqual(['first', 'second'])
  })

  it('sends at once when kicked during a retry wait', async () => {
    let fail = true
    const { outbox, queue, delivered } = setup(async (entry) => {
      if (fail) {
        fail = false
        throw new ApiError(0)
      }
      return sent(entry)
    })
    outbox.enqueue(A, { text: 'hi' })
    queue.kick()
    await flush()
    queue.kick()
    await flush()
    expect(delivered).toEqual(['hi'])
    expect(vi.getTimerCount()).toBe(0)
  })
})
