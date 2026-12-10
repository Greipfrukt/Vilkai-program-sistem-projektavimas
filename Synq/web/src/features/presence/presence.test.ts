import { describe, expect, it } from 'vitest'
import { applyPresence, onlineUserIds, type PresenceList } from './presence'

const list: PresenceList = {
  items: [
    { userId: 'a', status: 'ONLINE' },
    { userId: 'b', status: 'OFFLINE', lastSeenAtUtc: '2026-12-07T09:00:00Z' },
  ],
}

describe('applyPresence', () => {
  it('updates a known member', () => {
    expect(onlineUserIds(applyPresence(list, { userId: 'b', status: 'ONLINE' }))).toEqual(new Set(['a', 'b']))
  })

  it('adds a member it did not know', () => {
    expect(applyPresence(list, { userId: 'c', status: 'ONLINE' })?.items).toHaveLength(3)
  })

  it('returns the same list when nothing changed', () => {
    expect(applyPresence(list, { userId: 'a', status: 'ONLINE' })).toBe(list)
  })

  it('leaves presence that is not loaded alone', () => {
    expect(applyPresence(undefined, { userId: 'a', status: 'ONLINE' })).toBeUndefined()
  })
})

describe('onlineUserIds', () => {
  it('lists only online members', () => {
    expect(onlineUserIds(list)).toEqual(new Set(['a']))
    expect(onlineUserIds(undefined)).toEqual(new Set())
  })
})
