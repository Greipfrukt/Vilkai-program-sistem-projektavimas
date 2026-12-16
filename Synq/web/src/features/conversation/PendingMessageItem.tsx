import { Avatar } from '../../components/Avatar'
import { Button } from '../../components/Button'
import type { OutboxEntry } from '../../realtime/outbox'
import { MessageText } from './MessageText'

type Props = {
  entry: OutboxEntry
  senderId: string
  senderName: string
  names: Map<string, string>
  onRetry: () => void
  onDiscard: () => void
}

export function PendingMessageItem({ entry, senderId, senderName, names, onRetry, onDiscard }: Props) {
  const failed = entry.status === 'failed'
  return (
    <li className={`message message--pending${failed ? ' message--failed' : ''}`}>
      <Avatar name={senderName} colorKey={senderId} size={36} />
      <div className="message__main">
        <div className="message__header">
          <span className="message__sender">{senderName}</span>
          <span className="message__status" role="status">
            {failed ? 'Not sent' : entry.waiting ? 'Waiting for connection' : 'Sending…'}
          </span>
        </div>
        <p className="message__text">
          <MessageText text={entry.request.text} names={names} myUserId={senderId} />
        </p>
        {(failed || entry.waiting) && (
          <div className="message__actions">
            {failed && (
              <Button variant="ghost" size="sm" onClick={onRetry}>
                Retry
              </Button>
            )}
            <Button variant="ghost" size="sm" onClick={onDiscard}>
              Discard
            </Button>
          </div>
        )}
      </div>
    </li>
  )
}
