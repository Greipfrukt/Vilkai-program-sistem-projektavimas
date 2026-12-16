import { createContext, useContext } from 'react'
import type { Schemas } from '../../api/client'

export type OwnUser = Schemas['OwnUser']

export type AuthState =
  | { status: 'loading'; user: null }
  | { status: 'anonymous'; user: null }
  | { status: 'unreachable'; user: null }
  | { status: 'authenticated'; user: OwnUser }

export type AuthApi = AuthState & {
  restoreSession: () => Promise<void>
  signIn: (email: string, password: string) => Promise<void>
  register: (email: string, displayName: string, password: string) => Promise<void>
  signOut: () => Promise<void>
  updateDisplayName: (displayName: string) => Promise<void>
}

export const AuthContext = createContext<AuthApi | null>(null)

export function useAuth(): AuthApi {
  const ctx = useContext(AuthContext)
  if (!ctx) throw new Error('useAuth must be used inside <AuthProvider>')
  return ctx
}

/** Prisijungusio vartotojo duomenys; naudoti tik už <RequireAuth>. */
export function useCurrentUser(): OwnUser {
  const auth = useAuth()
  if (auth.status !== 'authenticated') throw new Error('useCurrentUser requires a signed-in user')
  return auth.user
}
