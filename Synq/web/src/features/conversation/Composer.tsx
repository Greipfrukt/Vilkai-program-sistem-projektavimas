import { useId, useState, type FormEvent, type KeyboardEvent } from 'react'
import { Button } from '../../components/Button'
import { canSendText, MESSAGE_MAX_LENGTH, messageTextLength } from './history'

const SHOW_COUNT_FROM = MESSAGE_MAX_LENGTH - 500

type Props = {
  placeholder: string
  sending: boolean
  onSend: (text: string, clear: () => void) => void
}

export function Composer({ placeholder, sending, onSend }: Props) {
  const [text, setText] = useState('')
  const countId = useId()
  const length = messageTextLength(text)
  const tooLong = length > MESSAGE_MAX_LENGTH
  const canSend = canSendText(text) && !sending

  const send = () => {
    if (canSend) {
      onSend(text, () => setText(''))
    }
  }

  const onSubmit = (event: FormEvent) => {
    event.preventDefault()
    send()
  }

  const onKeyDown = (event: KeyboardEvent<HTMLTextAreaElement>) => {
    if (event.key === 'Enter' && !event.shiftKey && !event.nativeEvent.isComposing) {
      event.preventDefault()
      send()
    }
  }

  return (
    <form className="composer" onSubmit={onSubmit}>
      <textarea
        className="composer__input"
        rows={1}
        value={text}
        placeholder={placeholder}
        aria-label="Message"
        aria-invalid={tooLong || undefined}
        aria-describedby={length >= SHOW_COUNT_FROM ? countId : undefined}
        onChange={(event) => setText(event.target.value)}
        onKeyDown={onKeyDown}
      />
      <div className="composer__footer">
        <span className="composer__hint">Enter to send, Shift+Enter for a new line</span>
        {length >= SHOW_COUNT_FROM && (
          <span id={countId} className={`composer__count${tooLong ? ' composer__count--over' : ''}`}>
            {length} / {MESSAGE_MAX_LENGTH}
          </span>
        )}
        <Button type="submit" size="sm" disabled={!canSend} loading={sending}>
          Send
        </Button>
      </div>
    </form>
  )
}
