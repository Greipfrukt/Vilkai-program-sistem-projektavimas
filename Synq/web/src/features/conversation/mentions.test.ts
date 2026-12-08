import { describe, expect, it } from 'vitest'
import { activeMentionQuery, encodeMentions, insertMention, parseMentions } from './mentions'

const ANA = '0c4a1b3e-7f2d-4e8a-9b6c-1d2e3f4a5b6c'
const ANA_MARIJA = '1d5b2c4f-8a3e-4f9b-8c7d-2e3f4a5b6c7d'

describe('parseMentions', () => {
  it('returns plain text as one part', () => {
    expect(parseMentions('hello')).toEqual([{ kind: 'text', text: 'hello' }])
  })

  it('splits mention tokens out of the text', () => {
    expect(parseMentions(`Hi <@${ANA}>, ready?`)).toEqual([
      { kind: 'text', text: 'Hi ' },
      { kind: 'mention', userId: ANA },
      { kind: 'text', text: ', ready?' },
    ])
  })

  it('handles mentions at the edges and next to each other', () => {
    expect(parseMentions(`<@${ANA}><@${ANA_MARIJA}>`)).toEqual([
      { kind: 'mention', userId: ANA },
      { kind: 'mention', userId: ANA_MARIJA },
    ])
  })

  it('leaves text that only looks like a mention', () => {
    expect(parseMentions('<@nope> mail@example.com')).toEqual([{ kind: 'text', text: '<@nope> mail@example.com' }])
  })
})

describe('activeMentionQuery', () => {
  it('finds the word after @ at the caret', () => {
    expect(activeMentionQuery('Hi @an', 6)).toEqual({ start: 3, query: 'an' })
  })

  it('works at the start and with an empty query', () => {
    expect(activeMentionQuery('@', 1)).toEqual({ start: 0, query: '' })
  })

  it('ignores @ inside a word such as an email', () => {
    expect(activeMentionQuery('mail@ex', 7)).toBeNull()
  })

  it('stops after a space', () => {
    expect(activeMentionQuery('@ana hi', 7)).toBeNull()
  })

  it('uses only the text before the caret', () => {
    expect(activeMentionQuery('@an and more', 3)).toEqual({ start: 0, query: 'an' })
  })
})

describe('insertMention', () => {
  it('replaces the query with the name and moves the caret after it', () => {
    expect(insertMention('Hi @an!', 3, 6, 'Ana')).toEqual({ text: 'Hi @Ana !', caret: 8 })
  })
})

describe('encodeMentions', () => {
  it('turns picked names into tokens', () => {
    expect(encodeMentions('Hi @Ana, look', [{ userId: ANA, displayName: 'Ana' }])).toBe(`Hi <@${ANA}>, look`)
  })

  it('prefers the longer name when names overlap', () => {
    const picked = [
      { userId: ANA, displayName: 'Ana' },
      { userId: ANA_MARIJA, displayName: 'Ana Marija' },
    ]
    expect(encodeMentions('@Ana Marija and @Ana', picked)).toBe(`<@${ANA_MARIJA}> and <@${ANA}>`)
  })

  it('leaves names that were not picked and partial words', () => {
    expect(encodeMentions('@Anatoly @Bob', [{ userId: ANA, displayName: 'Ana' }])).toBe('@Anatoly @Bob')
  })

  it('handles names with regex characters', () => {
    expect(encodeMentions('@J. (QA)', [{ userId: ANA, displayName: 'J. (QA)' }])).toBe(`<@${ANA}>`)
  })
})
