import { useCallback, useEffect, useState } from 'react'
import { Button } from '../../components/Button'
import { AuthCard } from './AuthCard'
import { useAuth } from './authContext'

export function ServerUnreachable() {
  const { restoreSession } = useAuth()
  const [checking, setChecking] = useState(false)

  const retry = useCallback(() => {
    setChecking(true)
    void restoreSession().finally(() => setChecking(false))
  }, [restoreSession])

  useEffect(() => {
    window.addEventListener('online', retry)
    return () => window.removeEventListener('online', retry)
  }, [retry])

  return (
    <AuthCard title="Can’t reach Synq" pageTitle="Can’t reach Synq">
      <p className="auth-card__text">Check your connection and try again.</p>
      <Button block loading={checking} onClick={retry}>
        Try again
      </Button>
    </AuthCard>
  )
}
