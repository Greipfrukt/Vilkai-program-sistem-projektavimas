import { describe, expect, it } from 'vitest'
import type { Schemas } from '../../api/client'
import { applyChannelUpdate } from './channelUpdate'

const channel: Schemas['Channel'] = {
  id: 'c-1',
  workspaceId: 'w-1',
  name: 'general',
  visibility: 'PUBLIC',
  archived: false,
  participantCount: 3,
  createdAtUtc: '2026-12-01T10:00:00Z',
  myAccess: { isParticipant: true, canRead: true, canWrite: true, canManage: false },
}

describe('applyChannelUpdate', () => {
  it('makes an archived channel read-only', () => {
    const next = applyChannelUpdate(channel, { channelId: 'c-1', name: 'general', archived: true })
    expect(next?.archived).toBe(true)
    expect(next?.myAccess).toEqual({ ...channel.myAccess, canWrite: false })
  })

  it('renames a channel and keeps write access', () => {
    const next = applyChannelUpdate(channel, { channelId: 'c-1', name: 'team', archived: false })
    expect(next).toEqual({ ...channel, name: 'team' })
  })

  it('ignores updates of other channels', () => {
    expect(applyChannelUpdate(channel, { channelId: 'c-2', name: 'x', archived: true })).toBe(channel)
  })

  it('does nothing when the channel is not loaded', () => {
    expect(applyChannelUpdate(undefined, { channelId: 'c-1', name: 'x', archived: true })).toBeUndefined()
  })
})
