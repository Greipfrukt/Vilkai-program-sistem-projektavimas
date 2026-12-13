import { describe, expect, it } from 'vitest'
import {
  isRevokedKey,
  isRevokedPath,
  openConversationId,
  withoutRevoked,
  withRevoked,
  type AccessRevoked,
} from './accessRevoked'

const W = 'ws-1'
const channel: AccessRevoked = { scope: 'CHANNEL', id: 'ch-1' }
const conversation: AccessRevoked = { scope: 'CONVERSATION', id: 'dm-1' }
const workspace: AccessRevoked = { scope: 'WORKSPACE', id: W }

describe('openConversationId', () => {
  it.each([
    ['/w/ws-1/c/ch-1', 'ch-1'],
    ['/w/ws-1/d/dm-1', 'dm-1'],
    ['/w/ws-1/c/ch-1/extra', 'ch-1'],
  ])('reads %s', (pathname, expected) => {
    expect(openConversationId(pathname, W)).toBe(expected)
  })

  it.each(['/w/ws-1', '/w/ws-1/members', '/w/ws-2/c/ch-1', '/'])('is null on %s', (pathname) => {
    expect(openConversationId(pathname, W)).toBeNull()
  })
})

describe('isRevokedPath', () => {
  const revoked = new Set(['ch-1'])

  it('is true when the open conversation was revoked', () => {
    expect(isRevokedPath('/w/ws-1/c/ch-1', W, revoked)).toBe(true)
  })

  it('is false for other conversations and pages', () => {
    expect(isRevokedPath('/w/ws-1/c/ch-2', W, revoked)).toBe(false)
    expect(isRevokedPath('/w/ws-1/search', W, revoked)).toBe(false)
  })
})

describe('isRevokedKey', () => {
  it.each([
    [['ws', W, 'conversations', 'ch-1', 'messages']],
    [['ws', W, 'conversations', 'ch-1', 'thread', 'root']],
    [['ws', W, 'conversations', 'ch-1', 'detail']],
    [['ws', W, 'channels', 'detail', 'ch-1']],
    [['ws', W, 'channels', 'participants', 'ch-1']],
    [['ws', W, 'search', 'messages', { q: 'hi' }]],
  ])('removes %j for a revoked channel', (key) => {
    expect(isRevokedKey(key, W, channel)).toBe(true)
  })

  it.each([
    [['ws', W, 'conversations', 'ch-2', 'messages']],
    [['ws', W, 'conversations', 'list']],
    [['ws', W, 'channels', 'joined']],
    [['ws', W, 'detail']],
    [['ws', 'ws-2', 'conversations', 'ch-1', 'messages']],
    [['workspaces', 'mine']],
  ])('keeps %j for a revoked channel', (key) => {
    expect(isRevokedKey(key, W, channel)).toBe(false)
  })

  it('removes a revoked direct conversation', () => {
    expect(isRevokedKey(['ws', W, 'conversations', 'dm-1', 'messages'], W, conversation)).toBe(true)
  })

  it('removes everything of a revoked workspace and nothing else', () => {
    expect(isRevokedKey(['ws', W, 'channels', 'joined'], W, workspace)).toBe(true)
    expect(isRevokedKey(['ws', 'ws-2', 'channels', 'joined'], W, workspace)).toBe(false)
    expect(isRevokedKey(['workspaces', 'mine'], W, workspace)).toBe(false)
  })
})

describe('withRevoked / withoutRevoked', () => {
  it('adds and removes ids without changing unchanged sets', () => {
    const empty: ReadonlySet<string> = new Set()
    const one = withRevoked(empty, 'ch-1')
    expect([...one]).toEqual(['ch-1'])
    expect(withRevoked(one, 'ch-1')).toBe(one)
    expect([...withoutRevoked(one, 'ch-1')]).toEqual([])
    expect(withoutRevoked(empty, 'ch-1')).toBe(empty)
  })
})
