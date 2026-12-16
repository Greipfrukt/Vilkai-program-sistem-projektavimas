import { useQueryClient } from '@tanstack/react-query'
import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { api, ApiError, call, setUnauthorizedHandler } from '../../api/client'
import { useToast } from '../../components/toastContext'
import { clearOutbox } from '../conversation/outboxStore'
import { AuthContext, type AuthApi, type AuthState } from './authContext'
import { stateAfterFailedRestore } from './sessionRestore'

/**
 * A-02 – sesijos būsena visai aplikacijai.
 * Paleidus: GET /sessions/current (cookie siunčia naršyklė, JS jo nemato – HttpOnly).
 * Bet koks 401 iš kito endpoint'o = sesija pasibaigė → išvalome duomenis ir grįžtame į prisijungimą.
 */
export function AuthProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<AuthState>({ status: 'loading', user: null })
  const queryClient = useQueryClient()
  const toast = useToast()
  const expiredNoticeShown = useRef(false)

  // Sesijos atkūrimas perkrovus puslapį.
  const restoreSession = useCallback(
    () =>
      call(api.GET('/sessions/current')).then(
        (session) => setState({ status: 'authenticated', user: session.user }),
        (error: unknown) => setState(stateAfterFailedRestore(error)),
      ),
    [],
  )

  useEffect(() => {
    void restoreSession()
  }, [restoreSession])

  const clearSession = useCallback(() => {
    clearOutbox()
    queryClient.clear()
    setState({ status: 'anonymous', user: null })
  }, [queryClient])

  useEffect(() => {
    setUnauthorizedHandler(() => {
      if (!expiredNoticeShown.current) {
        expiredNoticeShown.current = true
        toast.show({ kind: 'info', message: 'Your session has expired. Please sign in again.' })
      }
      clearSession()
    })
    return () => setUnauthorizedHandler(null)
  }, [clearSession, toast])

  const signIn = useCallback(async (email: string, password: string) => {
    const session = await call(api.POST('/sessions', { body: { email, password } }))
    expiredNoticeShown.current = false
    setState({ status: 'authenticated', user: session.user })
  }, [])

  const register = useCallback(async (email: string, displayName: string, password: string) => {
    // Sėkminga registracija iškart sukuria sesiją (201 + Set-Cookie).
    const session = await call(api.POST('/users', { body: { email, displayName, password } }))
    expiredNoticeShown.current = false
    setState({ status: 'authenticated', user: session.user })
  }, [])

  const signOut = useCallback(async () => {
    try {
      await call(api.DELETE('/sessions/current'))
    } catch (error) {
      // 401 = sesija jau negalioja; vis tiek išvalome vietinę būseną.
      if (!(error instanceof ApiError && error.status === 401)) throw error
    }
    clearSession()
  }, [clearSession])

  const updateDisplayName = useCallback(async (displayName: string) => {
    const user = await call(api.PATCH('/users/me', { body: { displayName } }))
    setState({ status: 'authenticated', user })
  }, [])

  const value = useMemo<AuthApi>(
    () => ({ ...state, restoreSession, signIn, register, signOut, updateDisplayName }),
    [state, restoreSession, signIn, register, signOut, updateDisplayName],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
