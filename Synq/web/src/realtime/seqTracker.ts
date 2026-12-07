export type SeqDecision =
  | { kind: 'show' }
  | { kind: 'gap'; afterSeq: number }
  | { kind: 'duplicate' }

export class SeqTracker<T = unknown> {
  private readonly last = new Map<string, number>()
  private readonly buffered = new Map<string, Map<number, T>>()

  lastSeq(conversationId: string): number {
    return this.last.get(conversationId) ?? 0
  }

  setLast(conversationId: string, seq: number): void {
    if (seq > this.lastSeq(conversationId)) {
      this.last.set(conversationId, seq)
    }
  }

  accept(conversationId: string, seq: number): SeqDecision {
    const last = this.lastSeq(conversationId)
    if (seq <= last) {
      return { kind: 'duplicate' }
    }
    if (seq === last + 1) {
      this.last.set(conversationId, seq)
      return { kind: 'show' }
    }
    return { kind: 'gap', afterSeq: last }
  }

  hold(conversationId: string, seq: number, item: T): void {
    if (seq <= this.lastSeq(conversationId)) {
      return
    }
    let buffer = this.buffered.get(conversationId)
    if (!buffer) {
      buffer = new Map()
      this.buffered.set(conversationId, buffer)
    }
    buffer.set(seq, item)
  }

  release(conversationId: string): T[] {
    const buffer = this.buffered.get(conversationId)
    if (!buffer) {
      return []
    }
    let last = this.lastSeq(conversationId)
    for (const seq of buffer.keys()) {
      if (seq <= last) {
        buffer.delete(seq)
      }
    }
    const released: T[] = []
    while (buffer.has(last + 1)) {
      last += 1
      released.push(buffer.get(last) as T)
      buffer.delete(last)
    }
    this.last.set(conversationId, last)
    if (buffer.size === 0) {
      this.buffered.delete(conversationId)
    }
    return released
  }

  bufferedCount(conversationId: string): number {
    return this.buffered.get(conversationId)?.size ?? 0
  }
}
