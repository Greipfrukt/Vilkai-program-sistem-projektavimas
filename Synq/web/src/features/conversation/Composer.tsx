import { useId, useLayoutEffect, useRef, useState, type FormEvent, type KeyboardEvent } from 'react'
import { Avatar } from '../../components/Avatar'
import { Button } from '../../components/Button'
import { canSendText, MESSAGE_MAX_LENGTH, messageTextLength } from './history'
import { activeMentionQuery, encodeMentions, insertMention, type MentionTarget } from './mentions'

const SHOW_COUNT_FROM = MESSAGE_MAX_LENGTH - 500
const MAX_SUGGESTIONS = 8

type Props = {
  placeholder: string
  members: MentionTarget[]
  onSend: (text: string) => void
  initialText?: string
  initialPicked?: MentionTarget[]
  onCancel?: () => void
  busy?: boolean
}

export function Composer({ placeholder, members, onSend, initialText, initialPicked, onCancel, busy }: Props) {
  const editing = onCancel !== undefined
  const [text, setText] = useState(initialText ?? '')
  const [caret, setCaret] = useState(initialText?.length ?? 0)
  const [picked, setPicked] = useState<MentionTarget[]>(initialPicked ?? [])
  const [highlight, setHighlight] = useState(0)
  const [dismissedAt, setDismissedAt] = useState<number | null>(null)
  const pendingCaret = useRef<number | null>(initialText?.length ?? null)
  const input = useRef<HTMLTextAreaElement>(null)
  const countId = useId()
  const listId = useId()

  const encoded = encodeMentions(text, picked)
  const length = messageTextLength(encoded)
  const tooLong = length > MESSAGE_MAX_LENGTH
  const canSend = canSendText(encoded) && !busy

  const mention = activeMentionQuery(text, caret)
  const suggestions =
    mention && mention.start !== dismissedAt
      ? members
          .filter((m) => m.displayName.toLowerCase().includes(mention.query.toLowerCase()))
          .slice(0, MAX_SUGGESTIONS)
      : []
  const open = suggestions.length > 0
  const active = Math.min(highlight, Math.max(suggestions.length - 1, 0))

  useLayoutEffect(() => {
    if (pendingCaret.current !== null && input.current) {
      input.current.setSelectionRange(pendingCaret.current, pendingCaret.current)
      pendingCaret.current = null
    }
  })

  const pick = (target: MentionTarget) => {
    if (!mention) return
    const next = insertMention(text, mention.start, caret, target.displayName)
    setText(next.text)
    setCaret(next.caret)
    pendingCaret.current = next.caret
    setPicked((current) => (current.some((p) => p.userId === target.userId) ? current : [...current, target]))
    setHighlight(0)
    input.current?.focus()
  }

  const send = () => {
    if (canSend) {
      onSend(encoded)
      if (!editing) {
        setText('')
        setCaret(0)
        setPicked([])
        setDismissedAt(null)
      }
    }
  }

  const onSubmit = (event: FormEvent) => {
    event.preventDefault()
    send()
  }

  const onKeyDown = (event: KeyboardEvent<HTMLTextAreaElement>) => {
    if (event.nativeEvent.isComposing) return
    if (open) {
      if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
        event.preventDefault()
        const step = event.key === 'ArrowDown' ? 1 : -1
        setHighlight((active + step + suggestions.length) % suggestions.length)
        return
      }
      if (event.key === 'Enter' || event.key === 'Tab') {
        event.preventDefault()
        pick(suggestions[active])
        return
      }
      if (event.key === 'Escape') {
        event.preventDefault()
        setDismissedAt(mention?.start ?? null)
        return
      }
    }
    if (event.key === 'Escape' && onCancel) {
      event.preventDefault()
      onCancel()
      return
    }
    if (event.key === 'Enter' && !event.shiftKey) {
      event.preventDefault()
      send()
    }
  }

  return (
    <form className={`composer${editing ? ' composer--editing' : ''}`} onSubmit={onSubmit}>
      {open && (
        <ul className="mention-list" id={listId} role="listbox" aria-label="Mention someone">
          {suggestions.map((m, index) => (
            <li
              key={m.userId}
              id={`${listId}-${index}`}
              role="option"
              aria-selected={index === active}
              className={`mention-list__item${index === active ? ' mention-list__item--active' : ''}`}
              onMouseDown={(event) => {
                event.preventDefault()
                pick(m)
              }}
            >
              <Avatar name={m.displayName} colorKey={m.userId} size={20} />
              {m.displayName}
            </li>
          ))}
        </ul>
      )}
      <textarea
        ref={input}
        className="composer__input"
        rows={1}
        autoFocus={editing}
        value={text}
        placeholder={placeholder}
        aria-label={editing ? 'Edit message' : 'Message'}
        aria-invalid={tooLong || undefined}
        aria-describedby={length >= SHOW_COUNT_FROM ? countId : undefined}
        aria-autocomplete="list"
        aria-controls={open ? listId : undefined}
        aria-expanded={open}
        aria-activedescendant={open ? `${listId}-${active}` : undefined}
        onChange={(event) => {
          setText(event.target.value)
          setCaret(event.target.selectionStart)
          setHighlight(0)
        }}
        onSelect={(event) => setCaret(event.currentTarget.selectionStart)}
        onKeyDown={onKeyDown}
      />
      <div className="composer__footer">
        <span className="composer__hint">
          {editing ? 'Enter to save, Esc to cancel' : 'Enter to send, Shift+Enter for a new line, @ to mention'}
        </span>
        {length >= SHOW_COUNT_FROM && (
          <span id={countId} className={`composer__count${tooLong ? ' composer__count--over' : ''}`}>
            {length} / {MESSAGE_MAX_LENGTH}
          </span>
        )}
        {onCancel && (
          <Button type="button" variant="ghost" size="sm" onClick={onCancel}>
            Cancel
          </Button>
        )}
        <Button type="submit" size="sm" disabled={!canSend}>
          {editing ? 'Save' : 'Send'}
        </Button>
      </div>
    </form>
  )
}
