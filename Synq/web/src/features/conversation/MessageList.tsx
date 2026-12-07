import type { ReactNode } from 'react'
import type { Message } from './history'
import { MessageItem } from './MessageItem'

type Props = {
  messages: Message[]
  names: Map<string, string>
  myUserId: string
  children?: ReactNode
}

export function MessageList({ messages, names, myUserId, children }: Props) {
  return (
    <ol className="message-list" aria-label="Messages">
      {messages.map((message) => (
        <MessageItem key={message.id} message={message} names={names} myUserId={myUserId} />
      ))}
      {children}
    </ol>
  )
}
