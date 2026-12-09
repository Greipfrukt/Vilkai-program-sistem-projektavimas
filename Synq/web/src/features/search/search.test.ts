import { describe, expect, it } from 'vitest'
import {
  activeFilterCount,
  buildSearchRequest,
  dateRangeError,
  EMPTY_FILTERS,
  filtersFromParams,
  searchParamsFor,
  conversationLabel,
  conversationPath,
  endOfDayUtc,
  highlightSegments,
  nextSearchOffset,
  normalizeQuery,
  startOfDayUtc,
  type SearchHit,
  type SearchHitPage,
} from './search'

function page(offset: number, count: number, total: number): SearchHitPage {
  return { offset, limit: 20, total, items: Array.from({ length: count }, () => ({}) as SearchHit) }
}

describe('normalizeQuery', () => {
  it('trims and collapses whitespace', () => {
    expect(normalizeQuery('  hello   world ')).toBe('hello world')
  })

  it('rejects queries shorter than two characters', () => {
    expect(normalizeQuery('')).toBeNull()
    expect(normalizeQuery('  a ')).toBeNull()
    expect(normalizeQuery('ab')).toBe('ab')
  })

  it('cuts queries to 200 characters', () => {
    expect(normalizeQuery('x'.repeat(250))).toHaveLength(200)
  })
})

describe('day range', () => {
  it('turns local dates into the start and end of that day', () => {
    expect(new Date(startOfDayUtc('2026-12-09')!).getTime()).toBe(new Date(2026, 11, 9).getTime())
    expect(new Date(endOfDayUtc('2026-12-09')!).getTime()).toBe(new Date(2026, 11, 9, 23, 59, 59, 999).getTime())
  })

  it('ignores empty or malformed dates', () => {
    expect(startOfDayUtc(undefined)).toBeUndefined()
    expect(startOfDayUtc('')).toBeUndefined()
    expect(endOfDayUtc('12/09/2026')).toBeUndefined()
  })
})

describe('buildSearchRequest', () => {
  it('drops empty filters', () => {
    expect(buildSearchRequest('hi', { conversationId: '', senderId: '', sort: 'relevance' })).toEqual({
      q: 'hi',
      conversationId: undefined,
      senderId: undefined,
      fromUtc: undefined,
      toUtc: undefined,
      sort: 'relevance',
    })
  })

  it('keeps set filters and converts dates', () => {
    const request = buildSearchRequest('hi', {
      conversationId: 'c-1',
      senderId: 'u-1',
      fromDate: '2026-12-01',
      toDate: '2026-12-09',
      sort: '-createdAtUtc',
    })
    expect(request.conversationId).toBe('c-1')
    expect(request.senderId).toBe('u-1')
    expect(request.fromUtc).toBe(startOfDayUtc('2026-12-01'))
    expect(request.toUtc).toBe(endOfDayUtc('2026-12-09'))
    expect(request.sort).toBe('-createdAtUtc')
  })
})

describe('nextSearchOffset', () => {
  it('continues after the loaded hits', () => {
    expect(nextSearchOffset(page(0, 20, 45))).toBe(20)
    expect(nextSearchOffset(page(20, 20, 45))).toBe(40)
  })

  it('stops at the total or on an empty page', () => {
    expect(nextSearchOffset(page(40, 5, 45))).toBeUndefined()
    expect(nextSearchOffset(page(0, 0, 45))).toBeUndefined()
  })
})

describe('highlightSegments', () => {
  it('splits the snippet around highlights', () => {
    expect(highlightSegments('find the cat here', [{ start: 9, length: 3 }])).toEqual([
      { text: 'find the ', match: false },
      { text: 'cat', match: true },
      { text: ' here', match: false },
    ])
  })

  it('sorts and merges overlapping highlights', () => {
    expect(
      highlightSegments('abcdefgh', [
        { start: 5, length: 2 },
        { start: 0, length: 3 },
        { start: 2, length: 2 },
      ]),
    ).toEqual([
      { text: 'abcd', match: true },
      { text: 'e', match: false },
      { text: 'fg', match: true },
      { text: 'h', match: false },
    ])
  })

  it('clamps highlights outside the snippet', () => {
    expect(highlightSegments('abc', [{ start: 2, length: 10 }, { start: 7, length: 1 }])).toEqual([
      { text: 'ab', match: false },
      { text: 'c', match: true },
    ])
  })

  it('returns plain text without highlights', () => {
    expect(highlightSegments('plain', [])).toEqual([{ text: 'plain', match: false }])
  })
})

describe('conversation links', () => {
  it('opens channels under /c and other conversations under /d', () => {
    expect(conversationPath('w-1', { conversationId: 'c-1', conversationType: 'CHANNEL' })).toBe('/w/w-1/c/c-1')
    expect(conversationPath('w-1', { conversationId: 'd-1', conversationType: 'DIRECT' })).toBe('/w/w-1/d/d-1')
    expect(conversationPath('w-1', { conversationId: 'g-1', conversationType: 'GROUP' })).toBe('/w/w-1/d/g-1')
  })

  it('prefixes channel names with #', () => {
    expect(conversationLabel({ conversationName: 'general', conversationType: 'CHANNEL' })).toBe('# general')
    expect(conversationLabel({ conversationName: 'Ana, Jonas', conversationType: 'GROUP' })).toBe('Ana, Jonas')
  })
})

describe('filters in the URL', () => {
  it('reads filters from search params', () => {
    const params = new URLSearchParams('q=hi&in=c-1&from=u-1&after=2026-12-01&before=2026-12-09&sort=newest')
    expect(filtersFromParams(params)).toEqual({
      conversationId: 'c-1',
      senderId: 'u-1',
      fromDate: '2026-12-01',
      toDate: '2026-12-09',
      sort: '-createdAtUtc',
    })
  })

  it('defaults to relevance without filters', () => {
    expect(filtersFromParams(new URLSearchParams('q=hi&sort=other'))).toEqual({
      conversationId: undefined,
      senderId: undefined,
      fromDate: undefined,
      toDate: undefined,
      sort: 'relevance',
    })
  })

  it('writes only the set values and round-trips', () => {
    const filters = { conversationId: 'c-1', senderId: '', sort: '-createdAtUtc' as const }
    const params = searchParamsFor('hi there', filters)
    expect(params.toString()).toBe('q=hi+there&in=c-1&sort=newest')
    expect(filtersFromParams(params)).toEqual({ ...EMPTY_FILTERS, conversationId: 'c-1', sort: '-createdAtUtc' })
    expect(searchParamsFor('', EMPTY_FILTERS).toString()).toBe('')
  })

  it('counts active filters without the sort', () => {
    expect(activeFilterCount(EMPTY_FILTERS)).toBe(0)
    expect(activeFilterCount({ sort: '-createdAtUtc', senderId: 'u-1', toDate: '2026-12-09' })).toBe(2)
  })

  it('flags an end date before the start date', () => {
    expect(dateRangeError({ sort: 'relevance', fromDate: '2026-12-09', toDate: '2026-12-01' })).toBeDefined()
    expect(dateRangeError({ sort: 'relevance', fromDate: '2026-12-09', toDate: '2026-12-09' })).toBeUndefined()
    expect(dateRangeError({ sort: 'relevance', fromDate: '2026-12-09' })).toBeUndefined()
  })
})
