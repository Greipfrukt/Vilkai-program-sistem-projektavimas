import { Navigate, Outlet, useLocation } from 'react-router-dom'
import { LoadingScreen } from '../../components/Spinner'
import { RealtimeProvider } from '../../realtime/RealtimeProvider'
import { useAuth } from './authContext'
import { ServerUnreachable } from './ServerUnreachable'

/** Neprisijungęs vartotojas nukreipiamas į /login; po prisijungimo grąžinamas atgal. */
export function RequireAuth() {
  const { status } = useAuth()
  const location = useLocation()

  if (status === 'loading') return <LoadingScreen label="Restoring session…" />
  if (status === 'unreachable') return <ServerUnreachable />
  if (status === 'anonymous') {
    return <Navigate to="/login" replace state={{ from: location.pathname + location.search }} />
  }
  return (
    <RealtimeProvider>
      <Outlet />
    </RealtimeProvider>
  )
}

/** /login ir /register prisijungusiam vartotojui nerodomi. */
export function GuestOnly() {
  const { status } = useAuth()
  const location = useLocation()
  const from = (location.state as { from?: string } | null)?.from ?? '/'

  if (status === 'loading') return <LoadingScreen label="Restoring session…" />
  if (status === 'unreachable') return <ServerUnreachable />
  if (status === 'authenticated') return <Navigate to={from} replace />
  return <Outlet />
}
