import { Page } from '../../layout/AppLayout'
import { Shell } from '../workspaces/WorkspaceLayout'
import { MyInvitationsList } from './MyInvitations'

export function MyInvitationsPage() {
  return (
    <Shell>
      <Page title="My invitations">
        <div className="invite-section">
          <MyInvitationsList />
        </div>
      </Page>
    </Shell>
  )
}
