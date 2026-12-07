import type { Message } from './history'
import { MessageItem } from './MessageItem'

export function MessageList({ messages }: { messages: Message[] }) {
  return (
    <ol className="message-list" aria-label="Messages">
      {messages.map((message) => (
        <MessageItem key={message.id} message={message} />
      ))}
    </ol>
  )
}
