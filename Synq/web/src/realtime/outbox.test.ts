import { describe, expect, it } from 'vitest'
import { Outbox } from './outbox'

const A = 'conversation-a'
const B = 'conversation-b'

function counterIds() {
  let n = 0
  return () => `id-${++n}`
}

describe('Outbox', () => {
  it('assigns a clientRequestId when enqueuing', () => {
    const outbox = new Outbox(counterIds())
    const entry = outbox.enqueue(A, { text: 'hi' })
    expect(entry).toEqual({
      conversationId: A,
      request: { text: 'hi', clientRequestId: 'id-1' },
      status: 'pending',
      attempts: 0,
    })
  })

  it('uses a random UUID by default', () => {
    const entry = new Outbox().enqueue(A, { text: 'hi' })
    expect(entry.request.clientRequestId).toMatch(/^[0-9a-f-]{36}$/)
  })

  it('hands out pending entries in order and marks them sending', () => {
    const outbox = new Outbox(counterIds())
    outbox.enqueue(A, { text: 'first' })
    outbox.enqueue(A, { text: 'second' })
    expect(outbox.next()?.request.text).toBe('first')
    expect(outbox.next()?.request.text).toBe('second')
    expect(outbox.next()).toBeUndefined()
    expect(outbox.list(A).map((e) => e.status)).toEqual(['sending', 'sending'])
  })

  it('removes an entry once acknowledged', () => {
    const outbox = new Outbox(counterIds())
    outbox.enqueue(A, { text: 'hi' })
    outbox.next()
    outbox.ack('id-1')
    expect(outbox.list(A)).toEqual([])
  })

  it('retries a retryable failure with the same clientRequestId', () => {
    const outbox = new Outbox(counterIds())
    outbox.enqueue(A, { text: 'hi' })
    outbox.next()
    outbox.fail('id-1', true)
    const again = outbox.next()
    expect(again?.request.clientRequestId).toBe('id-1')
    expect(again?.attempts).toBe(2)
  })

  it('keeps a non-retryable failure until the user retries it', () => {
    const outbox = new Outbox(counterIds())
    outbox.enqueue(A, { text: 'hi' })
    outbox.next()
    outbox.fail('id-1', false)
    expect(outbox.next()).toBeUndefined()
    expect(outbox.list(A)[0].status).toBe('failed')
    outbox.retry('id-1')
    expect(outbox.next()?.request.clientRequestId).toBe('id-1')
  })

  it('puts in-flight entries back after a reconnect', () => {
    const outbox = new Outbox(counterIds())
    outbox.enqueue(A, { text: 'hi' })
    outbox.next()
    outbox.requeueSending()
    expect(outbox.next()?.request.clientRequestId).toBe('id-1')
  })

  it('keeps an entry waiting for the connection without using up an attempt', () => {
    const outbox = new Outbox(counterIds())
    outbox.enqueue(A, { text: 'hi' })
    outbox.next()
    outbox.waitForConnection('id-1')
    expect(outbox.list(A)[0]).toMatchObject({ status: 'pending', attempts: 0, waiting: true })
    expect(outbox.next()?.attempts).toBe(1)
  })

  it('marks the whole queue waiting until something gets through', () => {
    const outbox = new Outbox(counterIds())
    outbox.enqueue(A, { text: 'failed' })
    outbox.next()
    outbox.fail('id-1', false)
    outbox.enqueue(A, { text: 'first' })
    outbox.enqueue(B, { text: 'second' })
    outbox.next()
    outbox.waitForConnection('id-2')
    expect(outbox.list(A).map((e) => e.waiting)).toEqual([false, true])
    expect(outbox.list(B)[0].waiting).toBe(true)
    outbox.next()
    outbox.ack('id-2')
    expect(outbox.list(B)[0].waiting).toBe(false)
  })

  it('discards an entry', () => {
    const outbox = new Outbox(counterIds())
    outbox.enqueue(A, { text: 'hi' })
    outbox.discard('id-1')
    expect(outbox.next()).toBeUndefined()
  })

  it('lists entries per conversation', () => {
    const outbox = new Outbox(counterIds())
    outbox.enqueue(A, { text: 'a' })
    outbox.enqueue(B, { text: 'b' })
    expect(outbox.list(B).map((e) => e.request.text)).toEqual(['b'])
  })

  it('returns copies so callers cannot change the queue', () => {
    const outbox = new Outbox(counterIds())
    const entry = outbox.enqueue(A, { text: 'hi' })
    entry.status = 'failed'
    expect(outbox.list(A)[0].status).toBe('pending')
  })

  it('resets attempts when the user retries', () => {
    const outbox = new Outbox(counterIds())
    outbox.enqueue(A, { text: 'hi' })
    outbox.next()
    outbox.fail('id-1', false)
    outbox.retry('id-1')
    expect(outbox.next()?.attempts).toBe(1)
  })

  it('notifies listeners and bumps the version on every change', () => {
    const outbox = new Outbox(counterIds())
    let calls = 0
    const unsubscribe = outbox.subscribe(() => calls++)
    outbox.enqueue(A, { text: 'hi' })
    outbox.next()
    outbox.fail('id-1', false)
    outbox.retry('id-1')
    outbox.discard('id-1')
    expect(calls).toBe(5)
    expect(outbox.version).toBe(5)
    unsubscribe()
    outbox.enqueue(A, { text: 'again' })
    expect(calls).toBe(5)
  })

  it('does not notify when nothing changed', () => {
    const outbox = new Outbox(counterIds())
    let calls = 0
    outbox.subscribe(() => calls++)
    outbox.next()
    outbox.ack('missing')
    outbox.discard('missing')
    outbox.requeueSending()
    expect(calls).toBe(0)
  })

  it('clears every entry', () => {
    const outbox = new Outbox(counterIds())
    outbox.enqueue(A, { text: 'a' })
    outbox.enqueue(B, { text: 'b' })
    outbox.clear()
    expect(outbox.list(A)).toEqual([])
    expect(outbox.list(B)).toEqual([])
  })
})
