import { ApiError, type Schemas } from '../api/client'
import { backoffDelay } from './backoff'
import type { Outbox, OutboxEntry } from './outbox'

type Message = Schemas['Message']

export const MAX_AUTO_ATTEMPTS = 3

export function isRetryable(error: unknown): boolean {
  if (!(error instanceof ApiError)) {
    return false
  }
  return error.status === 0 || error.status === 429 || error.status >= 500
}

export function isOffline(error: unknown): boolean {
  return error instanceof ApiError && error.status === 0
}

export function retryDelay(error: unknown, attempts: number, random?: () => number): number {
  if (error instanceof ApiError && error.retryAfterSeconds) {
    return error.retryAfterSeconds * 1000
  }
  return backoffDelay(attempts - 1, random)
}

export type SendQueueOptions = {
  outbox: Outbox
  send: (entry: OutboxEntry) => Promise<Message>
  onSent: (entry: OutboxEntry, message: Message) => void
  random?: () => number
}

export class SendQueue {
  private readonly options: SendQueueOptions
  private running = false
  private offlineAttempts = 0
  private retryTimer: ReturnType<typeof setTimeout> | null = null

  constructor(options: SendQueueOptions) {
    this.options = options
  }

  kick(): void {
    if (this.running) {
      return
    }
    if (this.retryTimer !== null) {
      clearTimeout(this.retryTimer)
      this.retryTimer = null
    }
    void this.run()
  }

  private async run(): Promise<void> {
    const { outbox, send, onSent, random } = this.options
    this.running = true
    try {
      for (let entry = outbox.next(); entry; entry = outbox.next()) {
        const id = entry.request.clientRequestId
        try {
          const message = await send(entry)
          this.offlineAttempts = 0
          outbox.ack(id)
          onSent(entry, message)
        } catch (error) {
          if (isOffline(error)) {
            this.offlineAttempts += 1
            outbox.waitForConnection(id)
            this.kickAfter(retryDelay(error, this.offlineAttempts, random))
            return
          }
          this.offlineAttempts = 0
          const retry = isRetryable(error) && entry.attempts < MAX_AUTO_ATTEMPTS
          outbox.fail(id, retry)
          if (retry) {
            this.kickAfter(retryDelay(error, entry.attempts, random))
            return
          }
        }
      }
    } finally {
      this.running = false
    }
  }

  private kickAfter(ms: number): void {
    this.retryTimer = setTimeout(() => {
      this.retryTimer = null
      this.kick()
    }, ms)
  }
}
