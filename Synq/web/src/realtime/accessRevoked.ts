import type { Schemas } from '../api/client'

export type AccessRevoked = Schemas['WsAccessRevoked']

const CONVERSATION_PATH = /^\/w\/([^/]+)\/[cd]\/([^/]+)/

export function openConversationId(pathname: string, workspaceId: string): string | null {
  const match = CONVERSATION_PATH.exec(pathname)
  return match && match[1] === workspaceId ? match[2] : null
}

export function isRevokedPath(pathname: string, workspaceId: string, revokedIds: ReadonlySet<string>): boolean {
  const conversationId = openConversationId(pathname, workspaceId)
  return conversationId !== null && revokedIds.has(conversationId)
}

export function isRevokedKey(key: readonly unknown[], workspaceId: string, event: AccessRevoked): boolean {
  if (key[0] !== 'ws') return false
  if (event.scope === 'WORKSPACE') return key[1] === event.id
  if (key[1] !== workspaceId) return false
  if (key[2] === 'conversations') return key[3] === event.id
  if (key[2] === 'channels') return key[4] === event.id
  return key[2] === 'search'
}

export function withRevoked(ids: ReadonlySet<string>, id: string): ReadonlySet<string> {
  return ids.has(id) ? ids : new Set(ids).add(id)
}

export function withoutRevoked(ids: ReadonlySet<string>, id: string): ReadonlySet<string> {
  if (!ids.has(id)) return ids
  const next = new Set(ids)
  next.delete(id)
  return next
}
