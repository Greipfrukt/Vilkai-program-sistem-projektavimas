import { useState, type FormEvent } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { ApiError, errorMessage } from '../../api/client'
import { Button } from '../../components/Button'
import { Alert } from '../../components/EmptyState'
import { TextField } from '../../components/TextField'
import { AuthCard } from './AuthCard'
import { useAuth } from './authContext'
import { hasErrors, LIMITS, validateEmail, type FieldErrors } from './validation'

type Field = 'email' | 'password'

export function LoginPage() {
  const { signIn } = useAuth()
  const navigate = useNavigate()
  const location = useLocation()
  const from = (location.state as { from?: string } | null)?.from ?? '/'

  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [errors, setErrors] = useState<FieldErrors<Field>>({})
  const [formError, setFormError] = useState<string>()
  const [submitting, setSubmitting] = useState(false)

  async function onSubmit(event: FormEvent) {
    event.preventDefault()
    const next = { email: validateEmail(email), password: password ? undefined : 'Enter your password.' }
    setErrors(next)
    setFormError(undefined)
    if (hasErrors(next)) return

    setSubmitting(true)
    try {
      await signIn(email.trim(), password)
      navigate(from, { replace: true })
    } catch (error) {
      // 401 INVALID_CREDENTIALS: tas pats tekstas, nesvarbu, ar blogas el. paštas, ar slaptažodis.
      if (error instanceof ApiError && error.status === 401) setErrors({ password: 'Invalid email or password.' })
      else setFormError(errorMessage(error))
      setPassword('')
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <AuthCard
      title="Sign in to Synq"
      pageTitle="Sign in"
      footer={
        <>
          No account yet? <Link to="/register" replace state={location.state}>
            Create an account
          </Link>
        </>
      }
    >
      <form className="auth-form" onSubmit={onSubmit} noValidate>
        {formError && <Alert>{formError}</Alert>}
        <TextField
          label="Email"
          type="email"
          name="email"
          autoComplete="username"
          maxLength={LIMITS.emailMax}
          value={email}
          onChange={(e) => setEmail(e.target.value)}
          error={errors.email}
          autoFocus
        />
        <TextField
          label="Password"
          type="password"
          name="password"
          autoComplete="current-password"
          maxLength={LIMITS.passwordMax}
          value={password}
          onChange={(e) => setPassword(e.target.value)}
          error={errors.password}
        />
        <Button type="submit" block loading={submitting}>
          Sign in
        </Button>
      </form>
    </AuthCard>
  )
}
