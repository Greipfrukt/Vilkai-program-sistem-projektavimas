export type MentionTarget = { userId: string; displayName: string }

export type TextPart = { kind: 'text'; text: string } | { kind: 'mention'; userId: string }

const MENTION_TOKEN = /<@([0-9a-fA-F-]{36})>/g
const MAX_QUERY_LENGTH = 50

export function parseMentions(text: string): TextPart[] {
  const parts: TextPart[] = []
  let last = 0
  for (const match of text.matchAll(MENTION_TOKEN)) {
    const index = match.index ?? 0
    if (index > last) {
      parts.push({ kind: 'text', text: text.slice(last, index) })
    }
    parts.push({ kind: 'mention', userId: match[1] })
    last = index + match[0].length
  }
  if (last < text.length) {
    parts.push({ kind: 'text', text: text.slice(last) })
  }
  return parts
}

export function activeMentionQuery(text: string, caret: number): { start: number; query: string } | null {
  const before = text.slice(0, caret)
  const at = before.lastIndexOf('@')
  if (at === -1) {
    return null
  }
  if (at > 0 && !/\s/.test(before[at - 1])) {
    return null
  }
  const query = before.slice(at + 1)
  if (query.length > MAX_QUERY_LENGTH || /\s/.test(query)) {
    return null
  }
  return { start: at, query }
}

export function insertMention(
  text: string,
  start: number,
  caret: number,
  displayName: string,
): { text: string; caret: number } {
  const inserted = `@${displayName} `
  return { text: text.slice(0, start) + inserted + text.slice(caret), caret: start + inserted.length }
}

function escapeRegExp(value: string): string {
  return value.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
}

export function encodeMentions(text: string, picked: MentionTarget[]): string {
  const byLongestName = [...picked].sort((a, b) => b.displayName.length - a.displayName.length)
  let result = text
  for (const target of byLongestName) {
    const pattern = new RegExp(`(^|\\s)@${escapeRegExp(target.displayName)}(?=$|[\\s.,!?;:)])`, 'g')
    result = result.replace(pattern, (_match, lead: string) => `${lead}<@${target.userId}>`)
  }
  return result
}

export function decodeMentions(text: string, names: Map<string, string>): { text: string; picked: MentionTarget[] } {
  const picked: MentionTarget[] = []
  const decoded = text.replace(MENTION_TOKEN, (token, userId: string) => {
    const displayName = names.get(userId)
    if (!displayName) {
      return token
    }
    if (!picked.some((p) => p.userId === userId)) {
      picked.push({ userId, displayName })
    }
    return `@${displayName}`
  })
  return { text: decoded, picked }
}
