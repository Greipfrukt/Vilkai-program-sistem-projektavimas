import type { Schemas } from '../api/client'

type SendMessageRequest = Schemas['SendMessageRequest']

export type OutboxStatus = 'pending' | 'sending' | 'failed'

export type OutboxEntry = {
  conversationId: string
  request: SendMessageRequest
  status: OutboxStatus
  attempts: number
  waiting?: boolean
}

export class Outbox {
  private readonly entries = new Map<string, OutboxEntry>()
  private readonly listeners = new Set<() => void>()
  private readonly newId: () => string
  private changes = 0

  constructor(newId: () => string = () => crypto.randomUUID()) {
    this.newId = newId
  }

  get version(): number {
    return this.changes
  }

  subscribe(listener: () => void): () => void {
    this.listeners.add(listener)
    return () => {
      this.listeners.delete(listener)
    }
  }

  enqueue(conversationId: string, message: Omit<SendMessageRequest, 'clientRequestId'>): OutboxEntry {
    const request = { ...message, clientRequestId: this.newId() }
    const entry: OutboxEntry = { conversationId, request, status: 'pending', attempts: 0 }
    this.entries.set(request.clientRequestId, entry)
    this.changed()
    return { ...entry }
  }

  next(): OutboxEntry | undefined {
    for (const entry of this.entries.values()) {
      if (entry.status === 'pending') {
        entry.status = 'sending'
        entry.attempts += 1
        this.changed()
        return { ...entry }
      }
    }
    return undefined
  }

  ack(clientRequestId: string): void {
    if (this.entries.delete(clientRequestId)) {
      this.setWaiting(false)
      this.changed()
    }
  }

  fail(clientRequestId: string, retryable: boolean): void {
    const entry = this.entries.get(clientRequestId)
    if (entry) {
      entry.status = retryable ? 'pending' : 'failed'
      this.setWaiting(false)
      this.changed()
    }
  }

  waitForConnection(clientRequestId: string): void {
    const entry = this.entries.get(clientRequestId)
    if (entry) {
      entry.status = 'pending'
      entry.attempts = Math.max(entry.attempts - 1, 0)
      this.setWaiting(true)
      this.changed()
    }
  }

  retry(clientRequestId: string): void {
    const entry = this.entries.get(clientRequestId)
    if (entry?.status === 'failed') {
      entry.status = 'pending'
      entry.attempts = 0
      this.changed()
    }
  }

  requeueSending(): void {
    let any = false
    for (const entry of this.entries.values()) {
      if (entry.status === 'sending') {
        entry.status = 'pending'
        any = true
      }
    }
    if (any) {
      this.changed()
    }
  }

  discard(clientRequestId: string): void {
    if (this.entries.delete(clientRequestId)) {
      this.changed()
    }
  }

  clear(): void {
    if (this.entries.size > 0) {
      this.entries.clear()
      this.changed()
    }
  }

  list(conversationId: string): OutboxEntry[] {
    return [...this.entries.values()].filter((e) => e.conversationId === conversationId).map((e) => ({ ...e }))
  }

  private setWaiting(waiting: boolean): void {
    for (const entry of this.entries.values()) {
      entry.waiting = waiting && entry.status !== 'failed'
    }
  }

  private changed(): void {
    this.changes += 1
    for (const listener of this.listeners) {
      listener()
    }
  }
}
