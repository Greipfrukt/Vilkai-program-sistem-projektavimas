import { Link } from 'react-router-dom'
import { EmptyState } from '../../components/EmptyState'
import { Page } from '../../layout/AppLayout'

export function AccessRemoved({ workspaceId }: { workspaceId: string }) {
  return (
    <Page title="Access removed">
      <EmptyState
        title="You no longer have access to this conversation"
        action={
          <Link to={`/w/${workspaceId}`} className="btn btn--secondary">
            Back to workspace
          </Link>
        }
      >
        You were removed from it, so its messages are no longer shown.
      </EmptyState>
    </Page>
  )
}
