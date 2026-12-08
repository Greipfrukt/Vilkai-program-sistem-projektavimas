import { SeqTracker } from '../../realtime/seqTracker'
import type { Message, MessageSlice } from './history'

export type LiveMessagesDeps = {
  newestSeq: (conversationId: string) => number | undefined
  show: (message: Message) => void
  fetchAfter: (conversationId: string, afterSeq: number) => Promise<MessageSlice>
}

export class LiveMessages {
  private readonly deps: LiveMessagesDeps
  private readonly tracker = new SeqTracker<Message>()
  private readonly catchingUp = new Set<string>()

  constructor(deps: LiveMessagesDeps) {
    this.deps = deps
  }

  created(message: Message): void {
    const conversationId = message.conversationId
    const newest = this.deps.newestSeq(conversationId)
    if (newest === undefined) {
      return
    }
    this.tracker.setLast(conversationId, newest)
    const decision = this.tracker.accept(conversationId, message.seq)
    if (decision.kind === 'show') {
      this.show(message)
      this.release(conversationId)
    } else if (decision.kind === 'gap') {
      this.tracker.hold(conversationId, message.seq, message)
      void this.catchUp(conversationId)
    }
  }

  async catchUp(conversationId: string): Promise<void> {
    if (this.catchingUp.has(conversationId)) {
      return
    }
    const newest = this.deps.newestSeq(conversationId)
    if (newest === undefined) {
      return
    }
    this.tracker.setLast(conversationId, newest)
    this.catchingUp.add(conversationId)
    try {
      let afterSeq = this.tracker.lastSeq(conversationId)
      for (;;) {
        const page = await this.deps.fetchAfter(conversationId, afterSeq)
        for (const message of page.items) {
          if (message.seq > this.tracker.lastSeq(conversationId)) {
            this.tracker.setLast(conversationId, message.seq)
            this.show(message)
          }
        }
        if (!page.hasMore || page.items.length === 0) {
          break
        }
        afterSeq = page.items[page.items.length - 1].seq
      }
      this.release(conversationId)
    } catch {
      return
    } finally {
      this.catchingUp.delete(conversationId)
    }
  }

  private release(conversationId: string): void {
    for (const message of this.tracker.release(conversationId)) {
      this.show(message)
    }
  }

  private show(message: Message): void {
    if (!message.parentMessageId) {
      this.deps.show(message)
    }
  }
}
