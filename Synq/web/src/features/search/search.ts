import type { Schemas } from '../../api/client'

export type SearchHit = Schemas['SearchHit']
export type SearchHitPage = Schemas['SearchHitPage']
export type SearchSort = 'relevance' | '-createdAtUtc'

export const SEARCH_LIMITS = { queryMin: 2, queryMax: 200, pageSize: 20 } as const

export type SearchFilters = {
  conversationId?: string
  senderId?: string
  fromDate?: string
  toDate?: string
  sort: SearchSort
}

export type SearchRequest = {
  q: string
  conversationId?: string
  senderId?: string
  fromUtc?: string
  toUtc?: string
  sort: SearchSort
}

export type Segment = { text: string; match: boolean }

export function normalizeQuery(text: string): string | null {
  const q = text.trim().replace(/\s+/g, ' ').slice(0, SEARCH_LIMITS.queryMax).trim()
  return q.length >= SEARCH_LIMITS.queryMin ? q : null
}

function parseDate(value: string | undefined): Date | null {
  const match = value ? /^(\d{4})-(\d{2})-(\d{2})$/.exec(value) : null
  if (!match) {
    return null
  }
  const date = new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3]))
  return Number.isNaN(date.getTime()) ? null : date
}

export function startOfDayUtc(value: string | undefined): string | undefined {
  return parseDate(value)?.toISOString()
}

export function endOfDayUtc(value: string | undefined): string | undefined {
  const date = parseDate(value)
  if (!date) {
    return undefined
  }
  date.setHours(23, 59, 59, 999)
  return date.toISOString()
}

export function buildSearchRequest(q: string, filters: SearchFilters): SearchRequest {
  return {
    q,
    conversationId: filters.conversationId || undefined,
    senderId: filters.senderId || undefined,
    fromUtc: startOfDayUtc(filters.fromDate),
    toUtc: endOfDayUtc(filters.toDate),
    sort: filters.sort,
  }
}

export function nextSearchOffset(page: SearchHitPage): number | undefined {
  const next = page.offset + page.items.length
  return page.items.length > 0 && next < page.total ? next : undefined
}

export function highlightSegments(snippet: string, highlights: SearchHit['highlights']): Segment[] {
  const ranges = highlights
    .map(({ start, length }) => [Math.max(0, start), Math.min(snippet.length, start + length)] as const)
    .filter(([start, end]) => end > start)
    .sort((a, b) => a[0] - b[0])
  const merged: [number, number][] = []
  for (const [start, end] of ranges) {
    const last = merged[merged.length - 1]
    if (last && start <= last[1]) {
      last[1] = Math.max(last[1], end)
    } else {
      merged.push([start, end])
    }
  }
  const segments: Segment[] = []
  let cursor = 0
  for (const [start, end] of merged) {
    if (start > cursor) {
      segments.push({ text: snippet.slice(cursor, start), match: false })
    }
    segments.push({ text: snippet.slice(start, end), match: true })
    cursor = end
  }
  if (cursor < snippet.length) {
    segments.push({ text: snippet.slice(cursor), match: false })
  }
  return segments
}

export function conversationPath(workspaceId: string, hit: Pick<SearchHit, 'conversationId' | 'conversationType'>) {
  const section = hit.conversationType === 'CHANNEL' ? 'c' : 'd'
  return `/w/${workspaceId}/${section}/${hit.conversationId}`
}

export function conversationLabel(hit: Pick<SearchHit, 'conversationName' | 'conversationType'>) {
  return hit.conversationType === 'CHANNEL' ? `# ${hit.conversationName}` : hit.conversationName
}

export const SEARCH_PARAMS = { q: 'q', in: 'in', from: 'from', after: 'after', before: 'before', sort: 'sort' } as const

const NEWEST = 'newest'

export const EMPTY_FILTERS: SearchFilters = { sort: 'relevance' }

export const CLEARED_FILTERS: Partial<SearchFilters> = {
  conversationId: undefined,
  senderId: undefined,
  fromDate: undefined,
  toDate: undefined,
}

export function filtersFromParams(params: URLSearchParams): SearchFilters {
  return {
    conversationId: params.get(SEARCH_PARAMS.in) || undefined,
    senderId: params.get(SEARCH_PARAMS.from) || undefined,
    fromDate: params.get(SEARCH_PARAMS.after) || undefined,
    toDate: params.get(SEARCH_PARAMS.before) || undefined,
    sort: params.get(SEARCH_PARAMS.sort) === NEWEST ? '-createdAtUtc' : 'relevance',
  }
}

export function searchParamsFor(q: string, filters: SearchFilters): URLSearchParams {
  const entries: [string, string | undefined][] = [
    [SEARCH_PARAMS.q, q || undefined],
    [SEARCH_PARAMS.in, filters.conversationId],
    [SEARCH_PARAMS.from, filters.senderId],
    [SEARCH_PARAMS.after, filters.fromDate],
    [SEARCH_PARAMS.before, filters.toDate],
    [SEARCH_PARAMS.sort, filters.sort === '-createdAtUtc' ? NEWEST : undefined],
  ]
  return new URLSearchParams(entries.filter((entry): entry is [string, string] => Boolean(entry[1])))
}

export function activeFilterCount(filters: SearchFilters): number {
  return [filters.conversationId, filters.senderId, filters.fromDate, filters.toDate].filter(Boolean).length
}

export function dateRangeError(filters: SearchFilters): string | undefined {
  const from = startOfDayUtc(filters.fromDate)
  const to = endOfDayUtc(filters.toDate)
  return from && to && from > to ? 'The end date is before the start date.' : undefined
}
