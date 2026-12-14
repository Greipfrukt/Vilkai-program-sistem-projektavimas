import { Button } from '../../components/Button'
import { useToast } from '../../components/toastContext'
import type { AssignableRole, MemberActions } from './memberPermissions'
import { ROLE_LABEL, useChangeMemberRole, type Member } from './queries'

const ASSIGNABLE_ROLES: AssignableRole[] = ['MEMBER', 'ADMINISTRATOR']

type RoleProps = {
  workspaceId: string
  member: Member
  actions: MemberActions
}

export function MemberRole({ workspaceId, member, actions }: RoleProps) {
  const changeRole = useChangeMemberRole(workspaceId)
  const toast = useToast()

  if (!actions.newRole) {
    return <span className={`role-badge role-badge--${member.role}`}>{ROLE_LABEL[member.role]}</span>
  }

  async function onChange(role: AssignableRole) {
    if (role === member.role) return
    try {
      await changeRole.mutateAsync({ userId: member.userId, role })
      toast.show({ kind: 'success', message: `${member.displayName} is now ${ROLE_LABEL[role].toLowerCase()}.` })
    } catch (e) {
      toast.error(e)
    }
  }

  return (
    <select
      className="field__control member-table__role"
      aria-label={`Role: ${member.displayName}`}
      value={member.role}
      disabled={changeRole.isPending}
      aria-busy={changeRole.isPending || undefined}
      onChange={(e) => void onChange(e.target.value as AssignableRole)}
    >
      {ASSIGNABLE_ROLES.map((role) => (
        <option key={role} value={role}>
          {ROLE_LABEL[role]}
        </option>
      ))}
    </select>
  )
}

type ActionProps = {
  member: Member
  actions: MemberActions
  canManage: boolean
  onMakeOwner: () => void
  onRemove: () => void
}

export function MemberRowActions({ member, actions, canManage, onMakeOwner, onRemove }: ActionProps) {
  if (member.role === 'OWNER') {
    return canManage ? <span className="muted">Owner can’t be removed</span> : null
  }

  return (
    <span className="member-table__buttons">
      {actions.canMakeOwner && (
        <Button variant="ghost" size="sm" aria-label={`Make owner: ${member.displayName}`} onClick={onMakeOwner}>
          Make owner
        </Button>
      )}
      {actions.canRemove && (
        <Button variant="secondary" size="sm" aria-label={`Remove ${member.displayName}`} onClick={onRemove}>
          Remove
        </Button>
      )}
    </span>
  )
}
