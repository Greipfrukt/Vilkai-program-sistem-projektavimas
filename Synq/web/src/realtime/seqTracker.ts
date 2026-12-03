export type SeqDecision =
  | { kind: 'show' }
  | { kind: 'gap'; afterSeq: number }
  | { kind: 'duplicate' }

export class SeqTracker {
  private readonly last = new Map<string, number>()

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
}
