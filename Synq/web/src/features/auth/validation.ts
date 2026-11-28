// Kliento validacija pagal Synq.yaml (RegisterRequest, SignInRequest, UpdateProfileRequest).
// Serveris tikrina tą patį – čia tik greitas atsakas vartotojui.

const EMAIL_RE = /^[^\s@]+@[^\s@]+\.[^\s@]+$/

export const LIMITS = {
  emailMax: 254,
  displayNameMax: 50,
  passwordMin: 8,
  passwordMax: 128,
} as const

export function validateEmail(value: string): string | undefined {
  const email = value.trim()
  if (!email) return 'Enter your email.'
  if (email.length > LIMITS.emailMax || !EMAIL_RE.test(email)) return 'Enter a valid email address.'
  return undefined
}

export function validateDisplayName(value: string): string | undefined {
  const name = value.trim()
  if (!name) return 'Enter your name.'
  if (name.length > LIMITS.displayNameMax) return `At most ${LIMITS.displayNameMax} characters.`
  return undefined
}

export function validateNewPassword(value: string): string | undefined {
  if (value.length < LIMITS.passwordMin) return `At least ${LIMITS.passwordMin} characters.`
  if (value.length > LIMITS.passwordMax) return `At most ${LIMITS.passwordMax} characters.`
  return undefined
}

export type FieldErrors<K extends string> = Partial<Record<K, string>>

export function hasErrors(errors: Record<string, string | undefined>): boolean {
  return Object.values(errors).some(Boolean)
}
