import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { BrowserRouter, Route, Routes } from 'react-router-dom'
import { ApiError } from './api/client'
import { ToastProvider } from './components/ToastProvider'
import { EmptyState } from './components/EmptyState'
import { AppLayout, Page } from './layout/AppLayout'
import { AuthProvider } from './features/auth/AuthProvider'

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      // 401/403/404 kartoti nėra prasmės – rodome klaidą iškart.
      retry: (failureCount, error) =>
        failureCount < 2 && !(error instanceof ApiError && [401, 403, 404, 422].includes(error.status)),
      refetchOnWindowFocus: false,
    },
  },
})

function App() {
  return (
    <QueryClientProvider client={queryClient}>
      <ToastProvider>
        <AuthProvider>
        <BrowserRouter>
          <Routes>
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
        </BrowserRouter>
        </AuthProvider>
      </ToastProvider>
    </QueryClientProvider>
  )
}

export default App
