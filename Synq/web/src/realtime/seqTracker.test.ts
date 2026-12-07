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

describe('SeqTracker buffer', () => {
  it('releases nothing when the buffer is empty', () => {
    expect(new SeqTracker<string>().release(A)).toEqual([])
  })

  it('releases buffered items in seq order after catch-up', () => {
    const tracker = new SeqTracker<string>()
    tracker.setLast(A, 5)
    tracker.hold(A, 8, 'm8')
    tracker.hold(A, 7, 'm7')
    tracker.setLast(A, 6)
    expect(tracker.release(A)).toEqual(['m7', 'm8'])
    expect(tracker.lastSeq(A)).toBe(8)
    expect(tracker.bufferedCount(A)).toBe(0)
  })

  it('stops at the next gap and keeps the rest', () => {
    const tracker = new SeqTracker<string>()
    tracker.setLast(A, 5)
    tracker.hold(A, 7, 'm7')
    tracker.hold(A, 9, 'm9')
    tracker.setLast(A, 6)
    expect(tracker.release(A)).toEqual(['m7'])
    expect(tracker.lastSeq(A)).toBe(7)
    expect(tracker.bufferedCount(A)).toBe(1)
  })

  it('drops buffered items already covered by catch-up', () => {
    const tracker = new SeqTracker<string>()
    tracker.setLast(A, 5)
    tracker.hold(A, 7, 'm7')
    tracker.hold(A, 8, 'm8')
    tracker.setLast(A, 7)
    expect(tracker.release(A)).toEqual(['m8'])
    expect(tracker.bufferedCount(A)).toBe(0)
  })

  it('releases after a live message fills the gap', () => {
    const tracker = new SeqTracker<string>()
    tracker.setLast(A, 5)
    tracker.hold(A, 7, 'm7')
    expect(tracker.accept(A, 6)).toEqual({ kind: 'show' })
    expect(tracker.release(A)).toEqual(['m7'])
  })

  it('ignores holding a known seq', () => {
    const tracker = new SeqTracker<string>()
    tracker.setLast(A, 5)
    tracker.hold(A, 5, 'm5')
    expect(tracker.bufferedCount(A)).toBe(0)
  })

  it('keeps buffers separate per conversation', () => {
    const tracker = new SeqTracker<string>()
    tracker.hold(A, 2, 'a2')
    tracker.hold(B, 2, 'b2')
    tracker.setLast(A, 1)
    expect(tracker.release(A)).toEqual(['a2'])
    expect(tracker.bufferedCount(B)).toBe(1)
  })
})
