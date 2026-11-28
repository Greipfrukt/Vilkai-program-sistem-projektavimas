import { Route, Routes } from 'react-router-dom'
import { EmptyState } from './components/EmptyState'
import { LoginPage } from './features/auth/LoginPage'
import { RegisterPage } from './features/auth/RegisterPage'
import { AppLayout, Page } from './layout/AppLayout'

export function AppRoutes() {
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />
      <Route path="/register" element={<RegisterPage />} />
      <Route
        path="*"
        element={
          <AppLayout rail={null} sidebar={null}>
            <Page title="Synq">
              <EmptyState title="Welcome to Synq">Workspaces and channels will appear here.</EmptyState>
            </Page>
          </AppLayout>
        }
      />
    </Routes>
  )
}
