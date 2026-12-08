import { emojiGlyph, emojiLabel, type ReactionSummary } from './reactions'

type Props = {
  reactions: ReactionSummary[]
  canReact: boolean
  onToggle: (emoji: string, add: boolean) => void
}

function describe(reaction: ReactionSummary): string {
  const people = reaction.count === 1 ? '1 person' : `${reaction.count} people`
  return `${emojiLabel(reaction.emoji)}: ${people}${reaction.reactedByMe ? ', including you' : ''}`
}

export function ReactionBar({ reactions, canReact, onToggle }: Props) {
  if (reactions.length === 0) {
    return null
  }
  return (
    <ul className="reactions" aria-label="Reactions">
      {reactions.map((reaction) => (
        <li key={reaction.emoji}>
          <button
            type="button"
            className={`reaction${reaction.reactedByMe ? ' reaction--mine' : ''}`}
            aria-pressed={reaction.reactedByMe}
            aria-label={describe(reaction)}
            title={describe(reaction)}
            disabled={!canReact}
            onClick={() => onToggle(reaction.emoji, !reaction.reactedByMe)}
          >
            <span aria-hidden>{emojiGlyph(reaction.emoji)}</span>
            <span className="reaction__count">{reaction.count}</span>
          </button>
        </li>
      ))}
    </ul>
  )
}
