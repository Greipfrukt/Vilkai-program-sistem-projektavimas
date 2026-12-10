import { useEffect, useRef, useState } from 'react'
import { readCursorTarget } from './conversations'
import { useConversations, useSetReadCursor } from './queries'

const MARK_READ_DELAY_MS = 400

function useDocumentVisible(): boolean {
  const [visible, setVisible] = useState(() => document.visibilityState === 'visible')
  useEffect(() => {
    const update = () => setVisible(document.visibilityState === 'visible')
    document.addEventListener('visibilitychange', update)
    return () => document.removeEventListener('visibilitychange', update)
  }, [])
  return visible
}

export function useMarkRead(workspaceId: string, conversationId: string, newestLoadedSeq: number | undefined) {
  const { data: list } = useConversations(workspaceId)
  const conversation = list?.items.find((c) => c.id === conversationId)
  const visible = useDocumentVisible()
  const setReadCursor = useSetReadCursor(workspaceId, conversationId)
  const { mutate } = setReadCursor
  const sent = useRef(0)
  const target = readCursorTarget(newestLoadedSeq, conversation)

  useEffect(() => {
    if (!visible || target === null || target <= sent.current) {
      return
    }
    const timer = setTimeout(() => {
      sent.current = target
      mutate(target, {
        onError: () => {
          sent.current = 0
        },
      })
    }, MARK_READ_DELAY_MS)
    return () => clearTimeout(timer)
  }, [visible, target, mutate])
}
