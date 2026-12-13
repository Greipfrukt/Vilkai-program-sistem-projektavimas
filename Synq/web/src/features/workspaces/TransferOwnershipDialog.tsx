import { errorMessage } from '../../api/client'
import { Button } from '../../components/Button'
import { Alert } from '../../components/EmptyState'
import { Modal } from '../../components/Modal'
import { useToast } from '../../components/toastContext'
import { useTransferOwnership, type Member, type Workspace } from './queries'

type Props = {
  workspace: Workspace
  member: Member
  onClose: () => void
}

export function TransferOwnershipDialog({ workspace, member, onClose }: Props) {
  const transfer = useTransferOwnership(workspace.id)
  const toast = useToast()

  function confirm() {
    if (transfer.isPending) return
    transfer.mutate(member.userId, {
      onSuccess: () => {
        toast.show({ kind: 'success', message: `${member.displayName} now owns ${workspace.name}.` })
        onClose()
      },
    })
  }

  return (
    <Modal
      open
      title="Transfer ownership"
      onClose={onClose}
      onSubmit={confirm}
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            Cancel
          </Button>
          <Button type="submit" variant="danger" loading={transfer.isPending}>
            Transfer ownership
          </Button>
        </>
      }
    >
      <p style={{ margin: 0 }}>
        Make <strong>{member.displayName}</strong> the owner of {workspace.name}? You will become an admin, and only the
        new owner can give ownership back.
      </p>
      {transfer.error && <Alert>{errorMessage(transfer.error)}</Alert>}
    </Modal>
  )
}
