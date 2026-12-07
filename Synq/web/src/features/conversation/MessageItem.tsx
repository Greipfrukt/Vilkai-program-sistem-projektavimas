import { Avatar } from '../../components/Avatar'
import type { Message } from './history'
import { MessageText } from './MessageText'

function formatTime(iso: string): string {
  return new Date(iso).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })
}

function formatFull(iso: string): string {
  return new Date(iso).toLocaleString()
}

type TextContext = { names: Map<string, string>; myUserId: string }

function MessageBody({ message, names, myUserId }: { message: Message } & TextContext) {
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
  return (
    <p className="message__text">
      <MessageText text={message.text ?? ''} names={names} myUserId={myUserId} />
    </p>
  )
}

export function MessageItem({ message, names, myUserId }: { message: Message } & TextContext) {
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
        <MessageBody message={message} names={names} myUserId={myUserId} />
      </div>
    </li>
  )
}
