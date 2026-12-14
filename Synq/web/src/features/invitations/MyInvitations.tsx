import { NavLink, useNavigate } from 'react-router-dom'
import { ApiError, errorMessage } from '../../api/client'
import { Button } from '../../components/Button'
import { Alert, EmptyState } from '../../components/EmptyState'
import { Spinner } from '../../components/Spinner'
import { useToast } from '../../components/toastContext'
import { invitationProblem, useJoinWorkspace, useMyInvitations } from './queries'
import './invitations.css'
import { Icon } from '../../components/Icon'

export function MyInvitationsList({ hideWhenEmpty = false }: { hideWhenEmpty?: boolean }) {
  const { data: invitations, error, isPending } = useMyInvitations()
  const join = useJoinWorkspace()
  const navigate = useNavigate()
  const toast = useToast()

  if (isPending) return hideWhenEmpty ? null : <Spinner label="Loading invitations" />
  if (error) return hideWhenEmpty ? null : <Alert>{errorMessage(error)}</Alert>
  if (invitations.length === 0) return hideWhenEmpty ? null : <EmptyState title="No pending invitations" />

  return (
    <ul className="invite-list">
      {invitations.map((inv) => {
        const joining = join.isPending && join.variables?.workspaceId === inv.workspaceId
        return (
          <li key={inv.id} className="invite-row">
            <div style={{ minWidth: 0 }}>
              <div className="invite-row__email">{inv.workspaceName}</div>
              <div className="muted invite-row__meta">
                From {inv.invitedBy.displayName} · expires {new Date(inv.expiresAtUtc).toLocaleDateString()}
              </div>
            </div>
            <Button
              size="sm"
              loading={joining}
              disabled={join.isPending && !joining}
              onClick={() =>
                join.mutate(
                  { workspaceId: inv.workspaceId, invitationId: inv.id },
                  {
                    onSuccess: () => navigate(`/w/${inv.workspaceId}`),
                    onError: (e) => {
                      if (e instanceof ApiError && e.code === 'ALREADY_MEMBER') navigate(`/w/${inv.workspaceId}`)
                      else toast.show({ kind: 'error', message: invitationProblem(e) ?? errorMessage(e) })
                    },
                  },
                )
              }
            >
              Join
            </Button>
          </li>
        )
      })}
    </ul>
  )
}

export function MyInvitationsRailButton() {
  const { data: invitations } = useMyInvitations()
  if (!invitations || invitations.length === 0) return null
  return (
    <NavLink
      to="/invitations"
      className="rail-item"
      title="Pending invitations"
      aria-label={`${invitations.length} pending invitations`}
    >
      <Icon name="mail" size={20} />
      <span className="rail-badge">{invitations.length}</span>
    </NavLink>
  )
}
