import { Avatar } from '../../components/Avatar'
import type { Message } from './history'

function formatTime(iso: string): string {
  return new Date(iso).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })
}

function formatFull(iso: string): string {
  return new Date(iso).toLocaleString()
}

function MessageBody({ message }: { message: Message }) {
  if (message.deleted) {
    return (
      <p className="message__text message__text--muted">
        {message.deletedBy === 'MODERATOR' ? 'This message was removed by a moderator.' : 'This message was deleted.'}
      </p>
    )
  }
  if (message.kind === 'SYSTEM') {
    return <p className="message__text message__text--muted">{message.text}</p>
  }
  return <p className="message__text">{message.text}</p>
}

export function MessageItem({ message }: { message: Message }) {
  const edited = !message.deleted && message.editVersion > 0
  return (
    <li className="message">
      <Avatar name={message.sender.displayName} colorKey={message.sender.userId} size={36} />
      <div className="message__main">
        <div className="message__header">
          <span className="message__sender">{message.sender.displayName}</span>
          <time className="message__time" dateTime={message.createdAtUtc} title={formatFull(message.createdAtUtc)}>
            {formatTime(message.createdAtUtc)}
          </time>
          {edited && (
            <span className="message__edited" title={message.editedAtUtc ? formatFull(message.editedAtUtc) : undefined}>
              (edited)
            </span>
          )}
        </div>
        <MessageBody message={message} />
      </div>
    </li>
  )
}
