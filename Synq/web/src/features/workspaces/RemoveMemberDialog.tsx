import { errorMessage } from '../../api/client'
import { Button } from '../../components/Button'
import { Alert } from '../../components/EmptyState'
import { Modal } from '../../components/Modal'
import { useToast } from '../../components/toastContext'
import { useRemoveMember, type Member, type Workspace } from './queries'

type Props = {
  workspace: Workspace
  member: Member
  onRemoved: () => void
  onClose: () => void
}

export function RemoveMemberDialog({ workspace, member, onRemoved, onClose }: Props) {
  const remove = useRemoveMember(workspace.id)
  const toast = useToast()

  function confirm() {
    if (remove.isPending) return
    remove.mutate(member.userId, {
      onSuccess: () => {
        toast.show({ kind: 'success', message: `${member.displayName} was removed from ${workspace.name}.` })
        onRemoved()
      },
    })
  }

  return (
    <Modal
      open
      title="Remove member"
      onClose={onClose}
      onSubmit={confirm}
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            Cancel
          </Button>
          <Button type="submit" variant="danger" loading={remove.isPending}>
            Remove
          </Button>
        </>
      }
    >
      <p style={{ margin: 0 }}>
        Remove <strong>{member.displayName}</strong> from {workspace.name}? They will lose access to all its channels
        and conversations. To come back, they will need a new invitation.
      </p>
      {remove.error && <Alert>{errorMessage(remove.error)}</Alert>}
    </Modal>
  )
}
