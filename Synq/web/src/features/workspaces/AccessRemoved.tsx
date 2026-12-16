import { AccessCard } from '../../layout/AccessCard'

export function AccessRemoved({ workspaceId }: { workspaceId: string }) {
  return (
    <AccessCard title="You don’t have access" to={`/w/${workspaceId}`} action="Back to my channels">
      You were removed from this conversation, so its messages are no longer shown.
    </AccessCard>
  )
}
