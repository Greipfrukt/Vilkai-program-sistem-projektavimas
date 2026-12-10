import { useEffect, useRef, useState, type KeyboardEvent, type RefObject } from 'react'
import { EMOJI_CATALOG, emojiLabel, gridMove } from './reactions'

const COLUMNS = 5

type Props = {
  mine: Set<string>
  onPick: (emoji: string) => void
  onClose: (returnFocus: boolean) => void
  anchor?: RefObject<HTMLElement | null>
}

export function EmojiPicker({ mine, onPick, onClose, anchor }: Props) {
  const [active, setActive] = useState(0)
  const root = useRef<HTMLDivElement>(null)
  const buttons = useRef<(HTMLButtonElement | null)[]>([])

  useEffect(() => {
    buttons.current[active]?.focus()
  }, [active])

  useEffect(() => {
    const onPointerDown = (event: PointerEvent) => {
      const target = event.target as Node
      if (root.current?.contains(target) || anchor?.current?.contains(target)) {
        return
      }
      onClose(false)
    }
    document.addEventListener('pointerdown', onPointerDown)
    return () => document.removeEventListener('pointerdown', onPointerDown)
  }, [onClose, anchor])

  const onKeyDown = (event: KeyboardEvent) => {
    if (event.key === 'Escape') {
      event.preventDefault()
      event.stopPropagation()
      onClose(true)
      return
    }
    const next = gridMove(active, event.key, EMOJI_CATALOG.length, COLUMNS)
    if (next !== null) {
      event.preventDefault()
      setActive(next)
    }
  }

  return (
    <div ref={root} className="emoji-picker" role="dialog" aria-label="Add reaction" onKeyDown={onKeyDown}>
      <div className="emoji-picker__grid" role="group" style={{ gridTemplateColumns: `repeat(${COLUMNS}, 1fr)` }}>
        {EMOJI_CATALOG.map((emoji, index) => (
          <button
            key={emoji.shortcode}
            ref={(element) => {
              buttons.current[index] = element
            }}
            type="button"
            className={`emoji-picker__item${mine.has(emoji.shortcode) ? ' emoji-picker__item--mine' : ''}`}
            tabIndex={index === active ? 0 : -1}
            aria-label={emojiLabel(emoji.shortcode)}
            aria-pressed={mine.has(emoji.shortcode)}
            title={emojiLabel(emoji.shortcode)}
            onFocus={() => setActive(index)}
            onClick={() => onPick(emoji.shortcode)}
          >
            {emoji.glyph}
          </button>
        ))}
      </div>
    </div>
  )
}
