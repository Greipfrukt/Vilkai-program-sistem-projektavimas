import { describe, expect, it } from 'vitest'
import { canLeaveWorkspace, canRemoveMember, memberActions } from './memberPermissions'

describe('canRemoveMember', () => {
  it.each([
    ['OWNER', 'OWNER', false],
    ['OWNER', 'ADMINISTRATOR', true],
    ['OWNER', 'MEMBER', true],
    ['ADMINISTRATOR', 'OWNER', false],
    ['ADMINISTRATOR', 'ADMINISTRATOR', false],
    ['ADMINISTRATOR', 'MEMBER', true],
    ['MEMBER', 'OWNER', false],
    ['MEMBER', 'ADMINISTRATOR', false],
    ['MEMBER', 'MEMBER', false],
  ] as const)('%s removing %s is %s', (myRole, targetRole, expected) => {
    expect(canRemoveMember(myRole, targetRole)).toBe(expected)
  })
})

describe('canLeaveWorkspace', () => {
  it('lets everyone but the owner leave', () => {
    expect(canLeaveWorkspace('MEMBER')).toBe(true)
    expect(canLeaveWorkspace('ADMINISTRATOR')).toBe(true)
    expect(canLeaveWorkspace('OWNER')).toBe(false)
  })
})

describe('memberActions', () => {
  const none = { newRole: null, canRemove: false, canMakeOwner: false }
  const owner = { userId: 'owner', role: 'OWNER' } as const
  const admin = { userId: 'admin', role: 'ADMINISTRATOR' } as const
  const member = { userId: 'member', role: 'MEMBER' } as const

  it('lets the owner promote, remove and hand over to a member', () => {
    expect(memberActions(owner, member)).toEqual({ newRole: 'ADMINISTRATOR', canRemove: true, canMakeOwner: true })
  })

  it('lets the owner demote an administrator', () => {
    expect(memberActions(owner, admin)).toEqual({ newRole: 'MEMBER', canRemove: true, canMakeOwner: true })
  })

  it('lets an administrator only remove members', () => {
    expect(memberActions(admin, member)).toEqual({ newRole: null, canRemove: true, canMakeOwner: false })
    expect(memberActions(admin, { userId: 'admin-2', role: 'ADMINISTRATOR' })).toEqual(none)
  })

  it('offers nothing to members, on yourself or on the owner', () => {
    expect(memberActions(member, { userId: 'member-2', role: 'MEMBER' })).toEqual(none)
    expect(memberActions(owner, owner)).toEqual(none)
    expect(memberActions(admin, admin)).toEqual(none)
    expect(memberActions(admin, owner)).toEqual(none)
  })
})
