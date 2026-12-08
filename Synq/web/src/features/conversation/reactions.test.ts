import { describe, expect, it } from 'vitest'
import { emojiGlyph, gridMove, toggleReaction } from './reactions'

describe('emojiGlyph', () => {
  it('maps known shortcodes and falls back to the code itself', () => {
    expect(emojiGlyph('thumbs_up')).toBe('👍')
    expect(emojiGlyph('party_parrot')).toBe(':party_parrot:')
  })
})

describe('toggleReaction', () => {
  const heart = { emoji: 'heart', count: 2, reactedByMe: false }

  it('adds a new reaction at the end', () => {
    expect(toggleReaction([heart], 'fire', true)).toEqual([heart, { emoji: 'fire', count: 1, reactedByMe: true }])
  })

  it('joins an existing reaction', () => {
    expect(toggleReaction([heart], 'heart', true)).toEqual([{ emoji: 'heart', count: 3, reactedByMe: true }])
  })

  it('does nothing when adding a reaction I already have', () => {
    const mine = [{ emoji: 'heart', count: 3, reactedByMe: true }]
    expect(toggleReaction(mine, 'heart', true)).toBe(mine)
  })

  it('leaves a reaction others still use', () => {
    expect(toggleReaction([{ emoji: 'heart', count: 3, reactedByMe: true }], 'heart', false)).toEqual([
      { emoji: 'heart', count: 2, reactedByMe: false },
    ])
  })

  it('drops a reaction when I was the last one', () => {
    expect(toggleReaction([heart, { emoji: 'fire', count: 1, reactedByMe: true }], 'fire', false)).toEqual([heart])
  })

  it('does nothing when removing a reaction I do not have', () => {
    const list = [heart]
    expect(toggleReaction(list, 'heart', false)).toBe(list)
    expect(toggleReaction(list, 'fire', false)).toBe(list)
  })
})

describe('gridMove', () => {
  const move = (index: number, key: string) => gridMove(index, key, 20, 5)

  it('moves left and right and stops at the ends', () => {
    expect(move(3, 'ArrowRight')).toBe(4)
    expect(move(19, 'ArrowRight')).toBe(19)
    expect(move(0, 'ArrowLeft')).toBe(0)
  })

  it('moves by a whole row up and down and stays put at the edges', () => {
    expect(move(2, 'ArrowDown')).toBe(7)
    expect(move(17, 'ArrowDown')).toBe(17)
    expect(move(7, 'ArrowUp')).toBe(2)
    expect(move(2, 'ArrowUp')).toBe(2)
  })

  it('jumps to the first and last item', () => {
    expect(move(9, 'Home')).toBe(0)
    expect(move(9, 'End')).toBe(19)
  })

  it('ignores other keys', () => {
    expect(move(9, 'a')).toBeNull()
  })
})
