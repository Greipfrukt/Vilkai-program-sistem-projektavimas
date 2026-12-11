import { Button } from '../../components/Button'
import { useToast } from '../../components/toastContext'
import type { MemberActions as Actions } from './memberPermissions'
import { ROLE_LABEL, useChangeMemberRole, type Member } from './queries'

type Props = {
  workspaceId: string
  member: Member
  actions: Actions
  onMakeOwner: () => void
  onRemove: () => void
}

export function MemberActions({ workspaceId, member, actions, onMakeOwner, onRemove }: Props) {
  const changeRole = useChangeMemberRole(workspaceId)
  const toast = useToast()
  const { newRole, canMakeOwner, canRemove } = actions

  async function onChangeRole() {
    if (!newRole) return
    try {
      await changeRole.mutateAsync({ userId: member.userId, role: newRole })
      toast.show({ kind: 'success', message: `${member.displayName} is now ${ROLE_LABEL[newRole].toLowerCase()}.` })
    } catch (e) {
      toast.error(e)
    }
  }

  return (
    <span className="member-row__actions">
      {newRole && (
        <Button
          variant="ghost"
          size="sm"
          aria-label={`Make ${ROLE_LABEL[newRole].toLowerCase()}: ${member.displayName}`}
          loading={changeRole.isPending}
          onClick={() => void onChangeRole()}
        >
          Make {ROLE_LABEL[newRole].toLowerCase()}
        </Button>
      )}
      {canMakeOwner && (
        <Button variant="ghost" size="sm" aria-label={`Make owner: ${member.displayName}`} onClick={onMakeOwner}>
          Make owner
        </Button>
      )}
      {canRemove && (
        <Button variant="ghost" size="sm" aria-label={`Remove ${member.displayName}`} onClick={onRemove}>
          Remove
        </Button>
      )}
    </span>
  )
}
