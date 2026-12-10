import { useRef, useState } from 'react'
import { ApiError, errorMessage } from '../../api/client'
import { Avatar } from '../../components/Avatar'
import { Button } from '../../components/Button'
import { Composer } from './Composer'
import { DeleteMessageDialog } from './DeleteMessageDialog'
import { EmojiPicker } from './EmojiPicker'
import type { Message } from './history'
import { decodeMentions, type MentionTarget } from './mentions'
import { messagePermissions, type ConversationRights } from './messagePermissions'
import { MessageText } from './MessageText'
import type { DeleteMessageInput, ToggleReactionInput } from './queries'
import { ReactionBar } from './ReactionBar'

function formatTime(iso: string): string {
  return new Date(iso).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })
}

function formatFull(iso: string): string {
  return new Date(iso).toLocaleString()
}

export type MessageActions = {
  members: MentionTarget[]
  rights: ConversationRights
  edit: (message: Message, text: string) => Promise<unknown>
  remove: (input: DeleteMessageInput) => Promise<unknown>
  react: (input: ToggleReactionInput) => void
  openThread?: (message: Message) => void
}

type TextContext = { names: Map<string, string>; myUserId: string }

type Props = { message: Message; actions?: MessageActions } & TextContext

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

function editErrorText(error: unknown): string {
  if (error instanceof ApiError && error.code === 'EDIT_CONFLICT') {
    return 'This message was changed somewhere else. Cancel to see the latest version, or save again to replace it.'
  }
  return errorMessage(error)
}

function MessageEditor({ message, names, actions, onDone }: { message: Message; names: Map<string, string>; actions: MessageActions; onDone: () => void }) {
  const [initial] = useState(() => decodeMentions(message.text ?? '', names))
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState<unknown>(null)

  const save = async (text: string) => {
    if (text === message.text) {
      onDone()
      return
    }
    setSaving(true)
    setError(null)
    try {
      await actions.edit(message, text)
      onDone()
    } catch (e) {
      setError(e)
    } finally {
      setSaving(false)
    }
  }

  return (
    <div className="message__editor">
      <Composer
        placeholder="Edit message"
        members={actions.members}
        initialText={initial.text}
        initialPicked={initial.picked}
        busy={saving}
        onSend={(text) => void save(text)}
        onCancel={onDone}
      />
      {error !== null && (
        <p className="message__error" role="alert">
          {editErrorText(error)}
        </p>
      )}
    </div>
  )
}

export function MessageItem({ message, names, myUserId, actions }: Props) {
  const [editing, setEditing] = useState(false)
  const [deleting, setDeleting] = useState(false)
  const [picking, setPicking] = useState(false)
  const reactButton = useRef<HTMLButtonElement>(null)
  const edited = !message.deleted && message.editVersion > 0
  const { canEdit, deleteAs } = actions
    ? messagePermissions(message, myUserId, actions.rights)
    : { canEdit: false, deleteAs: null }
  const showEditor = editing && canEdit
  const canReact = (actions?.rights.canWrite ?? false) && !message.deleted && message.kind === 'USER'
  const canOpenThread = actions?.openThread !== undefined && !message.parentMessageId && message.kind === 'USER'
  const canReply = canOpenThread && canReact
  const showToolbar = !showEditor && (canReact || canReply || canEdit || deleteAs !== null)

  const closePicker = (returnFocus: boolean) => {
    setPicking(false)
    if (returnFocus) {
      reactButton.current?.focus()
    }
  }

  const pick = (emoji: string) => {
    const mine = message.reactions.some((r) => r.emoji === emoji && r.reactedByMe)
    actions?.react({ message, emoji, add: !mine })
    closePicker(true)
  }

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
        {showEditor ? (
          <MessageEditor message={message} names={names} actions={actions} onDone={() => setEditing(false)} />
        ) : (
          <MessageBody message={message} names={names} myUserId={myUserId} />
        )}
        {!message.deleted && (
          <ReactionBar
            reactions={message.reactions}
            canReact={actions?.rights.canWrite ?? false}
            onToggle={(emoji, add) => actions?.react({ message, emoji, add })}
          />
        )}
        {canOpenThread && message.replyCount > 0 && (
          <button type="button" className="message__replies" onClick={() => actions?.openThread?.(message)}>
            {message.replyCount === 1 ? '1 reply' : `${message.replyCount} replies`}
            {message.lastReplyAtUtc && (
              <span className="message__replies-time"> · last reply {formatTime(message.lastReplyAtUtc)}</span>
            )}
          </button>
        )}
      </div>
      {showToolbar && (
        <div className={`message__toolbar${picking ? ' message__toolbar--open' : ''}`}>
          {canReact && (
            <Button
              ref={reactButton}
              variant="ghost"
              size="sm"
              aria-label="Add reaction"
              aria-haspopup="dialog"
              aria-expanded={picking}
              onClick={() => setPicking((open) => !open)}
            >
              React
            </Button>
          )}
          {canReply && (
            <Button variant="ghost" size="sm" aria-label="Reply in thread" onClick={() => actions?.openThread?.(message)}>
              Reply
            </Button>
          )}
          {canEdit && (
            <Button variant="ghost" size="sm" aria-label="Edit message" onClick={() => setEditing(true)}>
              Edit
            </Button>
          )}
          {deleteAs && (
            <Button
              variant="ghost"
              size="sm"
              aria-label={deleteAs === 'MODERATOR' ? 'Remove message' : 'Delete message'}
              onClick={() => setDeleting(true)}
            >
              {deleteAs === 'MODERATOR' ? 'Remove' : 'Delete'}
            </Button>
          )}
          {picking && (
            <EmojiPicker
              mine={new Set(message.reactions.filter((r) => r.reactedByMe).map((r) => r.emoji))}
              onPick={pick}
              onClose={closePicker}
              anchor={reactButton}
            />
          )}
        </div>
      )}
      {deleting && deleteAs && actions && (
        <DeleteMessageDialog
          message={message}
          asModerator={deleteAs === 'MODERATOR'}
          names={names}
          myUserId={myUserId}
          onConfirm={(reason) => actions.remove({ message, deletedBy: deleteAs, reason })}
          onClose={() => setDeleting(false)}
        />
      )}
    </li>
  )
}
