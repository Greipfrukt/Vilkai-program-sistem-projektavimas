import type { Schemas } from '../api/client'

type SendMessageRequest = Schemas['SendMessageRequest']

export type OutboxStatus = 'pending' | 'sending' | 'failed'

export type OutboxEntry = {
  conversationId: string
  request: SendMessageRequest
  status: OutboxStatus
  attempts: number
}

export class Outbox {
  private readonly entries = new Map<string, OutboxEntry>()
  private readonly newId: () => string

  constructor(newId: () => string = () => crypto.randomUUID()) {
    this.newId = newId
  }

  enqueue(conversationId: string, message: Omit<SendMessageRequest, 'clientRequestId'>): OutboxEntry {
    const request = { ...message, clientRequestId: this.newId() }
    const entry: OutboxEntry = { conversationId, request, status: 'pending', attempts: 0 }
    this.entries.set(request.clientRequestId, entry)
    return { ...entry }
  }

  next(): OutboxEntry | undefined {
    for (const entry of this.entries.values()) {
      if (entry.status === 'pending') {
        entry.status = 'sending'
        entry.attempts += 1
        return { ...entry }
      }
    }
    return undefined
  }

  ack(clientRequestId: string): void {
    this.entries.delete(clientRequestId)
  }

  fail(clientRequestId: string, retryable: boolean): void {
    const entry = this.entries.get(clientRequestId)
    if (entry) {
      entry.status = retryable ? 'pending' : 'failed'
    }
  }

  retry(clientRequestId: string): void {
    const entry = this.entries.get(clientRequestId)
    if (entry?.status === 'failed') {
      entry.status = 'pending'
    }
  }

  requeueSending(): void {
    for (const entry of this.entries.values()) {
      if (entry.status === 'sending') {
        entry.status = 'pending'
      }
    }
  }

  discard(clientRequestId: string): void {
    this.entries.delete(clientRequestId)
  }

  list(conversationId: string): OutboxEntry[] {
    return [...this.entries.values()].filter((e) => e.conversationId === conversationId).map((e) => ({ ...e }))
  }
}
