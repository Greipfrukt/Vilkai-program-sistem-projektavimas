import type { Schemas } from '../../api/client'

type WorkspaceRole = Schemas['WorkspaceRole']

export type AssignableRole = Schemas['ChangeRoleRequest']['role']

export type MemberActions = {
  newRole: AssignableRole | null
  canRemove: boolean
  canMakeOwner: boolean
}

const NO_ACTIONS: MemberActions = { newRole: null, canRemove: false, canMakeOwner: false }

export function canRemoveMember(myRole: WorkspaceRole, targetRole: WorkspaceRole): boolean {
  if (targetRole === 'OWNER') return false
  return myRole === 'OWNER' || (myRole === 'ADMINISTRATOR' && targetRole === 'MEMBER')
}

export function canLeaveWorkspace(myRole: WorkspaceRole): boolean {
  return myRole !== 'OWNER'
}

export function memberActions(
  me: { userId: string; role: WorkspaceRole },
  target: { userId: string; role: WorkspaceRole },
): MemberActions {
  if (me.userId === target.userId || target.role === 'OWNER') return NO_ACTIONS
  const isOwner = me.role === 'OWNER'
  return {
    newRole: isOwner ? (target.role === 'ADMINISTRATOR' ? 'MEMBER' : 'ADMINISTRATOR') : null,
    canRemove: canRemoveMember(me.role, target.role),
    canMakeOwner: isOwner,
  }
}
