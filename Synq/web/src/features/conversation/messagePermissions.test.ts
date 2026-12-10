import { describe, expect, it } from 'vitest'
import type { Message } from './history'
import { messagePermissions } from './messagePermissions'

const ME = '11111111-1111-4111-8111-111111111111'
const OTHER = '22222222-2222-4222-8222-222222222222'

function message(overrides: Partial<Message> = {}): Message {
  return {
    id: '33333333-3333-4333-8333-333333333333',
    conversationId: '44444444-4444-4444-8444-444444444444',
    seq: 1,
    kind: 'USER',
    sender: { userId: ME, displayName: 'Me' },
    text: 'hi',
    attachments: [],
    reactions: [],
    replyCount: 0,
    createdAtUtc: '2026-12-08T10:00:00Z',
    editVersion: 0,
    deleted: false,
    ...overrides,
  }
}

const writer = { canWrite: true, canModerate: false }
const moderator = { canWrite: true, canModerate: true }
const readOnly = { canWrite: false, canModerate: false }

describe('messagePermissions', () => {
  it('lets the author edit and delete while they can write', () => {
    expect(messagePermissions(message(), ME, writer)).toEqual({ canEdit: true, deleteAs: 'AUTHOR' })
  })

  it('takes everything away from the author when the conversation is read-only', () => {
    expect(messagePermissions(message(), ME, readOnly)).toEqual({ canEdit: false, deleteAs: null })
  })

  it('treats a moderator deleting their own message as the author', () => {
    expect(messagePermissions(message(), ME, moderator).deleteAs).toBe('AUTHOR')
  })

  it('lets a moderator delete but not edit messages of others', () => {
    expect(messagePermissions(message({ sender: { userId: OTHER, displayName: 'Other' } }), ME, moderator)).toEqual({
      canEdit: false,
      deleteAs: 'MODERATOR',
    })
  })

  it('gives nothing on messages of others without moderation rights', () => {
    expect(messagePermissions(message({ sender: { userId: OTHER, displayName: 'Other' } }), ME, writer)).toEqual({
      canEdit: false,
      deleteAs: null,
    })
  })

  it('gives nothing on deleted and system messages', () => {
    expect(messagePermissions(message({ deleted: true, text: null }), ME, moderator).deleteAs).toBeNull()
    expect(messagePermissions(message({ kind: 'SYSTEM' }), ME, moderator)).toEqual({ canEdit: false, deleteAs: null })
  })
})
