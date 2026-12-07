import type { ReactNode } from 'react'
import type { Message } from './history'
import { MessageItem } from './MessageItem'

export function MessageList({ messages, children }: { messages: Message[]; children?: ReactNode }) {
  return (
    <ol className="message-list" aria-label="Messages">
      {messages.map((message) => (
        <MessageItem key={message.id} message={message} />
      ))}
      {children}
    </ol>
  )
}
