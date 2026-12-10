import type { Schemas } from '../../api/client'

export type Presence = Schemas['Presence']
export type PresenceList = { items: Presence[] }

export function applyPresence(data: PresenceList | undefined, presence: Presence): PresenceList | undefined {
  if (!data) {
    return data
  }
  const index = data.items.findIndex((p) => p.userId === presence.userId)
  if (index === -1) {
    return { items: [...data.items, presence] }
  }
  if (data.items[index].status === presence.status && data.items[index].lastSeenAtUtc === presence.lastSeenAtUtc) {
    return data
  }
  const items = [...data.items]
  items[index] = presence
  return { items }
}

export function onlineUserIds(data: PresenceList | undefined): Set<string> {
  return new Set((data?.items ?? []).filter((p) => p.status === 'ONLINE').map((p) => p.userId))
}
