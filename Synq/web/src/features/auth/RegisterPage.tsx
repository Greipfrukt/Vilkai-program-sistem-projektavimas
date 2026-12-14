import { useState, type FormEvent } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { ApiError, errorMessage } from '../../api/client'
import { Button } from '../../components/Button'
import { Alert } from '../../components/EmptyState'
import { TextField } from '../../components/TextField'
import { AuthCard } from './AuthCard'
import { useAuth } from './authContext'
import {
  hasErrors,
  LIMITS,
  validateDisplayName,
  validateEmail,
  validateNewPassword,
  type FieldErrors,
} from './validation'

type Field = 'email' | 'displayName' | 'password'

export function RegisterPage() {
  const { register } = useAuth()
  const navigate = useNavigate()
  const location = useLocation()
  const from = (location.state as { from?: string } | null)?.from ?? '/'

  const [email, setEmail] = useState('')
  const [displayName, setDisplayName] = useState('')
  const [password, setPassword] = useState('')
  const [errors, setErrors] = useState<FieldErrors<Field>>({})
  const [formError, setFormError] = useState<string>()
  const [submitting, setSubmitting] = useState(false)

  async function onSubmit(event: FormEvent) {
    event.preventDefault()
    const next = {
      email: validateEmail(email),
      displayName: validateDisplayName(displayName),
      password: validateNewPassword(password),
    }
    setErrors(next)
    setFormError(undefined)
    if (hasErrors(next)) return

    setSubmitting(true)
    try {
      await register(email.trim(), displayName.trim(), password)
      navigate(from, { replace: true })
    } catch (error) {
      if (error instanceof ApiError && error.code === 'EMAIL_TAKEN') {
        setErrors({ email: 'An account with this email already exists.' })
      } else if (error instanceof ApiError && error.fieldErrors.length > 0) {
        setErrors({
          email: error.fieldError('email'),
          displayName: error.fieldError('displayName'),
          password: error.fieldError('password'),
        })
      } else {
        setFormError(errorMessage(error))
      }
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <AuthCard
      title="Create your account"
      pageTitle="Create account"
      footer={
        <>
          Already have an account? <Link to="/login" replace state={location.state}>
            Sign in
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
          label="Display name"
          name="displayName"
          autoComplete="nickname"
          maxLength={LIMITS.displayNameMax}
          value={displayName}
          onChange={(e) => setDisplayName(e.target.value)}
          error={errors.displayName}
        />
        <TextField
          label="Password"
          type="password"
          name="password"
          autoComplete="new-password"
          maxLength={LIMITS.passwordMax}
          value={password}
          onChange={(e) => setPassword(e.target.value)}
          error={errors.password}
          hint={`At least ${LIMITS.passwordMin} characters`}
        />
        <Button type="submit" block loading={submitting}>
          Create account
        </Button>
      </form>
    </AuthCard>
  )
}
