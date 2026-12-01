import { Link, Navigate, useOutletContext } from 'react-router-dom'
import { EmptyState } from '../../components/EmptyState'
import { LoadingScreen } from '../../components/Spinner'
import { Page } from '../../layout/AppLayout'
import { NoWorkspaces, Shell, type WorkspaceOutletContext } from './WorkspaceLayout'
import { lastWorkspace } from './lastWorkspace'
import { ROLE_LABEL, useMyWorkspaces } from './queries'

/** / – nukreipia į paskutinį (arba pirmą) workspace; jei jų nėra – kvietimas sukurti. */
export function HomeRedirect() {
  const { data: workspaces, isPending, isError } = useMyWorkspaces()

  if (isPending) {
    return (
      <Shell>
        <LoadingScreen label="Loading workspaces…" />
      </Shell>
    )
  }
  if (isError) {
    return (
      <Shell>
        <Page title="Synq">
          <EmptyState title="Could not load your workspaces">Check your connection and refresh the page.</EmptyState>
        </Page>
      </Shell>
    )
  }
  if (workspaces.length === 0) return <NoWorkspaces />

  const last = lastWorkspace()
  const target = workspaces.find((w) => w.id === last) ?? workspaces[0]
  return <Navigate to={`/w/${target.id}`} replace />
}

/** /w/:workspaceId – trumpa apžvalga. */
export function WorkspaceHome() {
  const { workspace } = useOutletContext<WorkspaceOutletContext>()
  return (
    <Page title={workspace.name}>
      <div className="ws-summary">
        <span>
          {workspace.memberCount} {workspace.memberCount === 1 ? 'member' : 'members'}
        </span>
        <span>
          Your role: <span className={`role-badge role-badge--${workspace.myRole}`}>{ROLE_LABEL[workspace.myRole]}</span>
        </span>
        <span>Created {new Date(workspace.createdAtUtc).toLocaleDateString()}</span>
      </div>
      <EmptyState
        title="Pick a channel to start chatting"
        action={
          <Link to={`/w/${workspace.id}/members`} className="btn btn--secondary">
            See members
          </Link>
        }
      >
        Channels and conversations are in the sidebar.
      </EmptyState>
    </Page>
  )
}
