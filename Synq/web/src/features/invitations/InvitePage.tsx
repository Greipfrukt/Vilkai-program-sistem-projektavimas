import { Link, useLocation, useNavigate, useParams } from 'react-router-dom'
import { ApiError, errorMessage } from '../../api/client'
import { Button } from '../../components/Button'
import { Alert } from '../../components/EmptyState'
import { LoadingScreen } from '../../components/Spinner'
import { useAuth } from '../auth/authContext'
import '../auth/auth.css'
import { invitationProblem, useInvitationPreview, useJoinWorkspace, type InvitationPreview } from './queries'
import './invitations.css'

const STATUS_TEXT: Record<Exclude<InvitationPreview['status'], 'PENDING'>, string> = {
  USED: 'This invitation has already been used.',
  EXPIRED: 'This invitation has expired. Ask for a new one.',
  REVOKED: 'This invitation was revoked.',
}

export function InvitePage() {
  const { token = '' } = useParams()
  const auth = useAuth()
  const preview = useInvitationPreview(token)

  if (preview.isPending || auth.status === 'loading') return <LoadingScreen label="Loading invitation…" />

  return (
    <div className="auth-page">
      <section className="auth-card">
        <div className="auth-card__brand">Synq</div>
        {preview.error ? (
          <Alert>{invitationProblem(preview.error) ?? errorMessage(preview.error)}</Alert>
        ) : (
          <InvitationDetails token={token} invitation={preview.data} />
        )}
        <p className="auth-card__switch">
          <Link to="/">Go to Synq</Link>
        </p>
      </section>
    </div>
  )
}

function InvitationDetails({ token, invitation }: { token: string; invitation: InvitationPreview }) {
  const auth = useAuth()
  const location = useLocation()
  const navigate = useNavigate()
  const join = useJoinWorkspace()

  const header = (
    <>
      <p className="invite-card__meta">{invitation.inviterDisplayName} invited you to join</p>
      <h1 className="invite-card__workspace">{invitation.workspaceName}</h1>
      <p className="invite-card__meta">
        For {invitation.maskedEmail} · expires {new Date(invitation.expiresAtUtc).toLocaleDateString()}
      </p>
    </>
  )

  if (invitation.status !== 'PENDING') {
    return (
      <>
        {header}
        <Alert>{STATUS_TEXT[invitation.status]}</Alert>
      </>
    )
  }

  // po login/register grįžta atgal čia
  if (auth.status !== 'authenticated') {
    const state = { from: location.pathname }
    return (
      <>
        {header}
        <div className="invite-card__actions">
          <Link to="/login" state={state} className="btn btn--primary btn--block">
            Log in to accept
          </Link>
          <Link to="/register" state={state} className="btn btn--secondary btn--block">
            Create an account
          </Link>
        </div>
        <p className="invite-card__meta" style={{ marginTop: 12 }}>
          Use the email address the invitation was sent to.
        </p>
      </>
    )
  }

  const error = join.error
  const alreadyMember = error instanceof ApiError && error.code === 'ALREADY_MEMBER'
  const wrongEmail = error instanceof ApiError && error.code === 'INVITATION_EMAIL_MISMATCH'
  const goToWorkspace = () => navigate(`/w/${invitation.workspaceId}`, { replace: true })

  return (
    <>
      {header}
      {wrongEmail && (
        <Alert>
          This invitation is for {invitation.maskedEmail}, but you are signed in as {auth.user.email}. Sign out and use
          that account.
        </Alert>
      )}
      {alreadyMember && <Alert kind="info">You are already a member of this workspace.</Alert>}
      {error && !wrongEmail && !alreadyMember && <Alert>{invitationProblem(error) ?? errorMessage(error)}</Alert>}

      <div className="invite-card__actions" style={{ marginTop: 14 }}>
        {alreadyMember ? (
          <Button block onClick={goToWorkspace}>
            Open workspace
          </Button>
        ) : wrongEmail ? (
          <Button block variant="secondary" onClick={() => void auth.signOut().catch(() => undefined)}>
            Sign out
          </Button>
        ) : (
          <Button
            block
            loading={join.isPending}
            onClick={() =>
              join.mutate({ workspaceId: invitation.workspaceId, invitationToken: token }, { onSuccess: goToWorkspace })
            }
          >
            Join {invitation.workspaceName}
          </Button>
        )}
      </div>
      <p className="invite-card__meta" style={{ marginTop: 12 }}>
        Signed in as {auth.user.email}
      </p>
    </>
  )
}
