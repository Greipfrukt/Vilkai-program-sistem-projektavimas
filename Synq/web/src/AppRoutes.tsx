import { Route, Routes } from 'react-router-dom'
import { GuestOnly, RequireAuth } from './features/auth/guards'
import { LoginPage } from './features/auth/LoginPage'
import { RegisterPage } from './features/auth/RegisterPage'
import { ChannelCatalogPage } from './features/channels/ChannelCatalogPage'
import { ChannelPage } from './features/channels/ChannelPage'
import { DirectConversationPage } from './features/conversation/DirectConversationPage'
import { InvitationsPage } from './features/invitations/InvitationsPage'
import { InvitePage } from './features/invitations/InvitePage'
import { MyInvitationsPage } from './features/invitations/MyInvitationsPage'
import { NotificationsPage } from './features/notifications/NotificationsPage'
import { SearchPage } from './features/search/SearchPage'
import { MembersPage } from './features/workspaces/MembersPage'
import { HomeRedirect, WorkspaceHome } from './features/workspaces/WorkspaceHome'
import { WorkspaceLayout } from './features/workspaces/WorkspaceLayout'

export function AppRoutes() {
  return (
    <Routes>
      {/* veikia ir neprisijungus */}
      <Route path="/invite/:token" element={<InvitePage />} />
      <Route element={<GuestOnly />}>
        <Route path="/login" element={<LoginPage />} />
        <Route path="/register" element={<RegisterPage />} />
      </Route>
      <Route element={<RequireAuth />}>
        <Route index element={<HomeRedirect />} />
        <Route path="/invitations" element={<MyInvitationsPage />} />
        <Route path="/w/:workspaceId" element={<WorkspaceLayout />}>
          <Route index element={<WorkspaceHome />} />
          <Route path="members" element={<MembersPage />} />
          <Route path="invitations" element={<InvitationsPage />} />
          <Route path="channels" element={<ChannelCatalogPage />} />
          <Route path="c/:channelId" element={<ChannelPage />} />
          <Route path="d/:conversationId" element={<DirectConversationPage />} />
          <Route path="search" element={<SearchPage />} />
          <Route path="notifications" element={<NotificationsPage />} />
        </Route>
        <Route path="*" element={<HomeRedirect />} />
      </Route>
    </Routes>
  )
}
