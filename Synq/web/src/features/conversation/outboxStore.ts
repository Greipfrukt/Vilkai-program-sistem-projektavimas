import { useQueryClient, type QueryClient } from '@tanstack/react-query'
import { useMemo, useSyncExternalStore } from 'react'
import { Outbox, type OutboxEntry } from '../../realtime/outbox'
import { SendQueue } from '../../realtime/sendQueue'
import { appendMessage, type HistoryData } from './history'
import { postMessage } from './queries'

const outbox = new Outbox()
let queue: SendQueue | null = null

function isMessagesKeyOf(conversationId: string, key: readonly unknown[]): boolean {
  return key[0] === 'ws' && key[2] === 'conversations' && key[3] === conversationId && key[4] === 'messages'
}

function sendQueue(queryClient: QueryClient): SendQueue {
  queue ??= new SendQueue({
    outbox,
    send: (entry) => postMessage(entry.conversationId, entry.request),
    onSent: (entry, message) => {
      queryClient.setQueriesData<HistoryData>(
        { predicate: (query) => isMessagesKeyOf(entry.conversationId, query.queryKey) },
        (data) => appendMessage(data, message),
      )
    },
  })
  return queue
}

const snapshots = new Map<string, { version: number; entries: OutboxEntry[] }>()

function entriesOf(conversationId: string): OutboxEntry[] {
  const cached = snapshots.get(conversationId)
  if (cached && cached.version === outbox.version) {
    return cached.entries
  }
  const entries = outbox.list(conversationId)
  snapshots.set(conversationId, { version: outbox.version, entries })
  return entries
}

const subscribe = (listener: () => void) => outbox.subscribe(listener)

export function clearOutbox() {
  outbox.clear()
}

export function resendOutbox(queryClient: QueryClient) {
  sendQueue(queryClient).kick()
}

export function useOutbox(conversationId: string) {
  const queryClient = useQueryClient()
  const entries = useSyncExternalStore(subscribe, () => entriesOf(conversationId))

  return useMemo(() => {
    const kick = () => sendQueue(queryClient).kick()
    return {
      entries,
      send: (text: string) => {
        outbox.enqueue(conversationId, { text: text.trim() })
        kick()
      },
      retry: (clientRequestId: string) => {
        outbox.retry(clientRequestId)
        kick()
      },
      discard: (clientRequestId: string) => outbox.discard(clientRequestId),
    }
  }, [conversationId, entries, queryClient])
}
