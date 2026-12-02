import { useState, type FormEvent } from 'react'
import { Navigate, useOutletContext } from 'react-router-dom'
import { ApiError, errorMessage } from '../../api/client'
import { Button } from '../../components/Button'
import { Alert, EmptyState } from '../../components/EmptyState'
import { Spinner } from '../../components/Spinner'
import { TextField } from '../../components/TextField'
import { useToast } from '../../components/toastContext'
import { Page } from '../../layout/AppLayout'
import { validateEmail } from '../auth/validation'
import { canManageWorkspace } from '../workspaces/queries'
import type { WorkspaceOutletContext } from '../workspaces/WorkspaceLayout'
import { useCreateInvitation, useRevokeInvitation, useWorkspaceInvitations, type CreatedInvitation } from './queries'
import './invitations.css'

export function InvitationsPage() {
  const { workspace } = useOutletContext<WorkspaceOutletContext>()
  if (!canManageWorkspace(workspace.myRole)) return <Navigate to={`/w/${workspace.id}`} replace />
  return <ManageInvitations workspaceId={workspace.id} />
}

function ManageInvitations({ workspaceId }: { workspaceId: string }) {
  const [email, setEmail] = useState('')
  const [error, setError] = useState<string>()
  const [created, setCreated] = useState<CreatedInvitation>()
  const create = useCreateInvitation(workspaceId)
  const toast = useToast()

  function onSubmit(event: FormEvent) {
    event.preventDefault()
    const problem = validateEmail(email)
    setError(problem)
    if (problem) return

    create.mutate(email.trim(), {
      onSuccess: (invitation) => {
        setCreated(invitation)
        setEmail('')
      },
      onError: (e) => {
        if (e instanceof ApiError && e.code === 'ALREADY_MEMBER') setError('This person is already a member.')
        else if (e instanceof ApiError && e.fieldError('email')) setError(e.fieldError('email'))
        else toast.error(e)
      },
    })
  }

  return (
    <Page title="Invitations">
      <section className="invite-section">
        <h2 className="invite-section__title">Invite someone</h2>
        <form className="invite-form" onSubmit={onSubmit} noValidate>
          <TextField
            label="Email"
            type="email"
            placeholder="name@example.com"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            error={error}
            maxLength={254}
          />
          <Button type="submit" loading={create.isPending}>
            Create link
          </Button>
        </form>
        {created && <CreatedLink invitation={created} onDone={() => setCreated(undefined)} />}
      </section>

      <section className="invite-section">
        <h2 className="invite-section__title">Pending</h2>
        <PendingInvitations workspaceId={workspaceId} />
      </section>
    </Page>
  )
}

// nuoroda grąžinama tik vieną kartą
function CreatedLink({ invitation, onDone }: { invitation: CreatedInvitation; onDone: () => void }) {
  const toast = useToast()

  async function copy() {
    try {
      await navigator.clipboard.writeText(invitation.link)
      toast.show({ kind: 'success', message: 'Link copied.' })
    } catch {
      toast.show({ kind: 'error', message: 'Could not copy. Select the link and copy it manually.' })
    }
  }

  return (
    <div className="invite-link">
      <p className="invite-link__text">
        Send this link to <strong>{invitation.email}</strong>. It is shown only once and expires on{' '}
        {new Date(invitation.expiresAtUtc).toLocaleDateString()}.
      </p>
      <div className="invite-link__row">
        <input
          className="field__control"
          readOnly
          value={invitation.link}
          aria-label="Invitation link"
          onFocus={(e) => e.target.select()}
        />
        <Button onClick={copy}>Copy</Button>
        <Button variant="ghost" onClick={onDone}>
          Done
        </Button>
      </div>
    </div>
  )
}

function PendingInvitations({ workspaceId }: { workspaceId: string }) {
  const { data: invitations, error, isPending } = useWorkspaceInvitations(workspaceId)
  const revoke = useRevokeInvitation(workspaceId)
  const toast = useToast()

  if (isPending) return <Spinner label="Loading invitations" />
  if (error) return <Alert>{errorMessage(error)}</Alert>
  if (invitations.length === 0) return <EmptyState title="No pending invitations" />

  return (
    <ul className="invite-list">
      {invitations.map((inv) => {
        const revoking = revoke.isPending && revoke.variables === inv.id
        return (
          <li key={inv.id} className="invite-row">
            <div style={{ minWidth: 0 }}>
              <div className="invite-row__email">{inv.email}</div>
              <div className="muted invite-row__meta">
                Invited by {inv.invitedBy.displayName} · expires {new Date(inv.expiresAtUtc).toLocaleDateString()}
              </div>
            </div>
            <Button
              variant="secondary"
              size="sm"
              loading={revoking}
              onClick={() =>
                revoke.mutate(inv.id, {
                  onSuccess: () => toast.show({ kind: 'success', message: `Invitation to ${inv.email} revoked.` }),
                  onError: (e) => toast.error(e),
                })
              }
            >
              Revoke
            </Button>
          </li>
        )
      })}
    </ul>
  )
}
