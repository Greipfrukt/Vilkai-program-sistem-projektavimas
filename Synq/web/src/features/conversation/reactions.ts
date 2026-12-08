import type { Schemas } from '../../api/client'

export type ReactionSummary = Schemas['ReactionSummary']

export const EMOJI_CATALOG: { shortcode: string; glyph: string }[] = [
  { shortcode: 'thumbs_up', glyph: '👍' },
  { shortcode: 'thumbs_down', glyph: '👎' },
  { shortcode: 'heart', glyph: '❤️' },
  { shortcode: 'joy', glyph: '😂' },
  { shortcode: 'smile', glyph: '😄' },
  { shortcode: 'wink', glyph: '😉' },
  { shortcode: 'thinking', glyph: '🤔' },
  { shortcode: 'open_mouth', glyph: '😮' },
  { shortcode: 'cry', glyph: '😢' },
  { shortcode: 'angry', glyph: '😠' },
  { shortcode: 'clap', glyph: '👏' },
  { shortcode: 'pray', glyph: '🙏' },
  { shortcode: 'fire', glyph: '🔥' },
  { shortcode: 'tada', glyph: '🎉' },
  { shortcode: 'rocket', glyph: '🚀' },
  { shortcode: 'eyes', glyph: '👀' },
  { shortcode: 'white_check_mark', glyph: '✅' },
  { shortcode: 'x', glyph: '❌' },
  { shortcode: '100', glyph: '💯' },
  { shortcode: 'ok_hand', glyph: '👌' },
]

const GLYPHS = new Map(EMOJI_CATALOG.map((e) => [e.shortcode, e.glyph]))

export function emojiGlyph(shortcode: string): string {
  return GLYPHS.get(shortcode) ?? `:${shortcode}:`
}

export function emojiLabel(shortcode: string): string {
  return shortcode.replace(/_/g, ' ')
}

export function toggleReaction(reactions: ReactionSummary[], emoji: string, add: boolean): ReactionSummary[] {
  const index = reactions.findIndex((r) => r.emoji === emoji)
  const current = index === -1 ? undefined : reactions[index]
  if (add) {
    if (current?.reactedByMe) {
      return reactions
    }
    if (!current) {
      return [...reactions, { emoji, count: 1, reactedByMe: true }]
    }
    const next = [...reactions]
    next[index] = { emoji, count: current.count + 1, reactedByMe: true }
    return next
  }
  if (!current?.reactedByMe) {
    return reactions
  }
  if (current.count <= 1) {
    return reactions.filter((r) => r.emoji !== emoji)
  }
  const next = [...reactions]
  next[index] = { emoji, count: current.count - 1, reactedByMe: false }
  return next
}

export function gridMove(index: number, key: string, count: number, columns: number): number | null {
  switch (key) {
    case 'ArrowRight':
      return Math.min(index + 1, count - 1)
    case 'ArrowLeft':
      return Math.max(index - 1, 0)
    case 'ArrowDown':
      return index + columns < count ? index + columns : index
    case 'ArrowUp':
      return index - columns >= 0 ? index - columns : index
    case 'Home':
      return 0
    case 'End':
      return count - 1
    default:
      return null
  }
}
