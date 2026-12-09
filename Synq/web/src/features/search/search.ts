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
