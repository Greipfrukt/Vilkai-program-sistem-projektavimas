import { useNavigate } from 'react-router-dom'
import { errorMessage } from '../../api/client'
import { Button } from '../../components/Button'
import { Alert } from '../../components/EmptyState'
import { Modal } from '../../components/Modal'
import { useToast } from '../../components/toastContext'
import { useCurrentUser } from '../auth/authContext'
import { canLeaveWorkspace } from './memberPermissions'
import { useLeaveWorkspace, type Workspace } from './queries'

export function LeaveWorkspaceDialog({ workspace, onClose }: { workspace: Workspace; onClose: () => void }) {
  const me = useCurrentUser()
  const leave = useLeaveWorkspace(workspace.id)
  const toast = useToast()
  const navigate = useNavigate()

  if (!canLeaveWorkspace(workspace.myRole)) {
    return (
      <Modal open title="Leave workspace" onClose={onClose} footer={<Button onClick={onClose}>Got it</Button>}>
        <p style={{ margin: 0 }}>
          You own {workspace.name}, so you can’t leave it yet. First choose “Make owner” next to another member.
        </p>
      </Modal>
    )
  }

  function confirm() {
    if (leave.isPending) return
    leave.mutate(me.id, {
      onSuccess: () => {
        toast.show({ kind: 'success', message: `You left ${workspace.name}.` })
        navigate('/', { replace: true })
      },
    })
  }

  return (
    <Modal
      open
      title="Leave workspace"
      onClose={onClose}
      onSubmit={confirm}
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            Cancel
          </Button>
          <Button type="submit" variant="danger" loading={leave.isPending}>
            Leave
          </Button>
        </>
      }
    >
      <p style={{ margin: 0 }}>
        Leave <strong>{workspace.name}</strong>? You will lose access to all its channels and conversations. To come
        back, you will need a new invitation.
      </p>
      {leave.error && <Alert>{errorMessage(leave.error)}</Alert>}
    </Modal>
  )
}
