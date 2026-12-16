import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useState, type ReactNode } from 'react'
import { Link, NavLink, Outlet, useMatch, useParams } from 'react-router-dom'
import { ApiError } from '../../api/client'
import { Button } from '../../components/Button'
import { EmptyState } from '../../components/EmptyState'
import { LoadingScreen } from '../../components/Spinner'
import { AccessCard } from '../../layout/AccessCard'
import { AppLayout, Page } from '../../layout/AppLayout'
import { SidebarSkeleton } from '../../layout/NavSkeleton'
import { useRealtimeWorkspace } from '../../realtime/realtimeContext'
import { UserMenu } from '../auth/UserMenu'
import { ChannelSidebarSection } from '../channels/ChannelSidebarSection'
import { useLiveChannels } from '../channels/useLiveChannels'
import { ConversationSidebarSection } from '../conversation/ConversationSidebarSection'
import { ConversationPageSkeleton } from '../conversation/ConversationSkeleton'
import { useLiveMessages } from '../conversation/useLiveMessages'
import { useLivePresence } from '../presence/queries'
import { MyInvitationsList } from '../invitations/MyInvitations'
import { NotificationsNavItem } from '../notifications/NotificationsNavItem'
import { useLiveNotifications } from '../notifications/useLiveNotifications'
import { SearchNavItem } from '../search/SearchNavItem'
import { AccessRemoved } from './AccessRemoved'
import { CreateWorkspaceDialog } from './CreateWorkspaceDialog'
import { rememberWorkspace } from './lastWorkspace'
import { forgetOtherWorkspaces, useWorkspace, type Workspace } from './queries'
import { useAccessRevoked } from './useAccessRevoked'
import { WorkspaceRail } from './WorkspaceRail'
import { Icon } from '../../components/Icon'

/** Kontekstas vaikiniams maršrutams: <Outlet context={workspace} />. */
export type WorkspaceOutletContext = { workspace: Workspace }

/** Rėmas be pasirinkto workspace: juosta + vartotojo meniu. */
export function Shell({ sidebar, children }: { sidebar?: ReactNode; children: ReactNode }) {
  return (
    <AppLayout
      rail={<WorkspaceRail />}
      sidebar={
        <>
          {sidebar ?? <div className="sidebar__scroll" />}
          <div className="sidebar__footer">
            <UserMenu />
          </div>
        </>
      }
    >
      {children}
    </AppLayout>
  )
}

/** /w/:workspaceId/* – pasirinkto workspace rėmas. */
export function WorkspaceLayout() {
  const { workspaceId = '' } = useParams()
  const { data: workspace, error, isPending } = useWorkspace(workspaceId)
  const onChannel = useMatch('/w/:workspaceId/c/:channelId')
  const onConversation = useMatch('/w/:workspaceId/d/:conversationId')
  const queryClient = useQueryClient()
  useRealtimeWorkspace(workspaceId)
  useLiveMessages(workspaceId)
  useLiveChannels(workspaceId)
  useLivePresence(workspaceId)
  useLiveNotifications()
  const accessRevoked = useAccessRevoked(workspaceId)

  // Perjungus workspace išmetami kito workspace kanalai, nariai ir t.t. –
  // jie nebus parodyti net trumpam ir nebus siunčiamos jų užklausos.
  useEffect(() => {
    forgetOtherWorkspaces(queryClient, workspaceId)
  }, [queryClient, workspaceId])

  useEffect(() => {
    if (workspace) rememberWorkspace(workspace.id)
  }, [workspace])

  if (isPending) {
    return (
      <Shell sidebar={<SidebarSkeleton label="Loading workspace…" />}>
        {onChannel || onConversation ? (
          <ConversationPageSkeleton label="Loading conversation…" />
        ) : (
          <LoadingScreen label="Loading page…" />
        )}
      </Shell>
    )
  }

  if (!workspace) {
    if (error instanceof ApiError && (error.status === 404 || error.status === 403)) {
      return (
        <Shell>
          <AccessCard title="You don’t have access to this workspace" to="/" action="Go to my workspaces">
            It doesn’t exist or you’re no longer a member.
          </AccessCard>
        </Shell>
      )
    }
    return (
      <Shell>
        <Page title="Workspace">
          <EmptyState
            title="Could not load workspace"
            action={
              <Link to="/" className="btn btn--secondary">
                Go to my workspaces
              </Link>
            }
          >
            Check your connection and try again.
          </EmptyState>
        </Page>
      </Shell>
    )
  }

  return (
    <Shell sidebar={<WorkspaceSidebar workspace={workspace} />}>
      {accessRevoked ? (
        <AccessRemoved workspaceId={workspace.id} />
      ) : (
        <Outlet key={workspace.id} context={{ workspace } satisfies WorkspaceOutletContext} />
      )}
    </Shell>
  )
}

function WorkspaceSidebar({ workspace }: { workspace: Workspace }) {
  const base = `/w/${workspace.id}`
  return (
    <>
      <div className="sidebar__header">
        <span className="sidebar__title" title={workspace.name}>
          {workspace.name}
        </span>
      </div>
      <div className="sidebar__scroll">
        <div className="nav-section">
          <NavLink to={base} end className="nav-item">
            <span className="nav-item__icon" aria-hidden>
              <Icon name="home" />
            </span>
            <span className="nav-item__label">Overview</span>
          </NavLink>
          <SearchNavItem workspaceId={workspace.id} />
          <NotificationsNavItem workspaceId={workspace.id} />
          <NavLink to={`${base}/members`} className="nav-item">
            <span className="nav-item__icon" aria-hidden>
              <Icon name="users" />
            </span>
            <span className="nav-item__label">Members</span>
            <span className="muted">{workspace.memberCount}</span>
          </NavLink>
        </div>
        <ChannelSidebarSection workspace={workspace} />
        <ConversationSidebarSection workspaceId={workspace.id} />
      </div>
    </>
  )
}

/** / – vartotojas be workspace mato kvietimą sukurti pirmą. */
export function NoWorkspaces() {
  const [creating, setCreating] = useState(false)
  const queryClient = useQueryClient()

  useEffect(() => {
    forgetOtherWorkspaces(queryClient, '')
  }, [queryClient])

  return (
    <Shell>
      <Page title="Synq">
        <EmptyState
          title="You are not in any workspace yet"
          action={<Button onClick={() => setCreating(true)}>Create workspace</Button>}
        >
          Create one for your team, or ask someone to invite you.
        </EmptyState>
        <div className="invite-section no-workspaces__invites">
          <MyInvitationsList hideWhenEmpty />
        </div>
        <CreateWorkspaceDialog open={creating} onClose={() => setCreating(false)} />
      </Page>
    </Shell>
  )
}
