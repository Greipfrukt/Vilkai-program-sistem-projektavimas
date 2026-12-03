import { describe, expect, it } from 'vitest'
import { SeqTracker } from './seqTracker'

const A = 'conversation-a'
const B = 'conversation-b'

describe('SeqTracker', () => {
  it('starts every conversation at 0', () => {
    expect(new SeqTracker().lastSeq(A)).toBe(0)
  })

  it('shows the next seq and advances', () => {
    const tracker = new SeqTracker()
    tracker.setLast(A, 5)
    expect(tracker.accept(A, 6)).toEqual({ kind: 'show' })
    expect(tracker.lastSeq(A)).toBe(6)
  })

  it('reports a gap without advancing', () => {
    const tracker = new SeqTracker()
    tracker.setLast(A, 5)
    expect(tracker.accept(A, 8)).toEqual({ kind: 'gap', afterSeq: 5 })
    expect(tracker.lastSeq(A)).toBe(5)
  })

  it.each([3, 5])('ignores a known seq (%i)', (seq) => {
    const tracker = new SeqTracker()
    tracker.setLast(A, 5)
    expect(tracker.accept(A, seq)).toEqual({ kind: 'duplicate' })
    expect(tracker.lastSeq(A)).toBe(5)
  })

  it('shows seq 1 in an unknown conversation', () => {
    expect(new SeqTracker().accept(A, 1)).toEqual({ kind: 'show' })
  })

  it('keeps conversations separate', () => {
    const tracker = new SeqTracker()
    tracker.setLast(A, 5)
    expect(tracker.accept(B, 1)).toEqual({ kind: 'show' })
    expect(tracker.lastSeq(A)).toBe(5)
    expect(tracker.lastSeq(B)).toBe(1)
  })

  it('never moves lastSeq backwards', () => {
    const tracker = new SeqTracker()
    tracker.setLast(A, 5)
    tracker.setLast(A, 3)
    expect(tracker.lastSeq(A)).toBe(5)
  })
})
