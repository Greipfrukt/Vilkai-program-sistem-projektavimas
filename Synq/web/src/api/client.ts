// A-01 – vienintelis kelias į REST API. Tipai generuojami iš Synq.yaml (npm run gen:api), rankiniu būdu jų nerašome.
import createClient from 'openapi-fetch'
import type { components, paths } from './schema'

export type Schemas = components['schemas']
type ErrorBody = Schemas['Error']
type FieldError = Schemas['FieldError']

/** Klaida pagal kontrakto Error schemą. `message` visada saugu rodyti vartotojui. */
export class ApiError extends Error {
  readonly status: number
  readonly code: string
  readonly correlationId?: string
  readonly fieldErrors: FieldError[]
  readonly retryAfterSeconds?: number

  constructor(status: number, body?: Partial<ErrorBody>, retryAfterSeconds?: number) {
    super(body?.message ?? fallbackMessage(status, retryAfterSeconds))
    this.name = 'ApiError'
    this.status = status
    this.code = body?.code ?? fallbackCode(status)
    this.correlationId = body?.correlationId
    this.fieldErrors = body?.fieldErrors ?? []
    this.retryAfterSeconds = retryAfterSeconds
  }

  /** Lauko klaidos tekstas iš 422 VALIDATION_FAILED, jei serveris jį grąžino. */
  fieldError(field: string): string | undefined {
    return this.fieldErrors.find((f) => f.field === field)?.message
  }
}

function fallbackCode(status: number): string {
  if (status === 0) return 'NETWORK_ERROR'
  if (status === 401) return 'AUTH_REQUIRED'
  if (status === 403) return 'FORBIDDEN'
  if (status === 404) return 'NOT_FOUND'
  if (status === 429) return 'RATE_LIMITED'
  if (status >= 500) return 'INTERNAL_ERROR'
  return 'BAD_REQUEST'
}

function fallbackMessage(status: number, retryAfter?: number): string {
  if (status === 0) return 'Cannot reach the server. Check your connection and try again.'
  if (status === 401) return 'Please sign in to continue.'
  if (status === 403) return 'You do not have access to this.'
  if (status === 404) return 'This item does not exist or was deleted.'
  if (status === 429) return `Too many requests. Try again in ${retryAfter ?? 5} s.`
  if (status >= 500) return 'Something went wrong on our side. Please try again.'
  return 'The request could not be completed.'
}

function isErrorBody(value: unknown): value is ErrorBody {
  return typeof value === 'object' && value !== null && 'code' in value && 'message' in value
}

export const api = createClient<paths>({ baseUrl: '/api/v1', credentials: 'include' })

// Atsakymai, kuriuose 401 yra įprastas rezultatas (blogi duomenys, dar neprisijungta), o ne pasibaigusi sesija.
const AUTH_ENDPOINTS = [/\/api\/v1\/sessions$/, /\/api\/v1\/sessions\/current$/, /\/api\/v1\/users$/]

let unauthorizedHandler: (() => void) | null = null

/** AuthProvider užregistruoja, ką daryti gavus 401 (išvalyti sesiją ir nukreipti į prisijungimą). */
export function setUnauthorizedHandler(handler: (() => void) | null) {
  unauthorizedHandler = handler
}

type FetchResult<T> = { data?: T; error?: unknown; response: Response }

/**
 * Išpakuoja openapi-fetch atsakymą: grąžina `data` arba meta `ApiError`.
 * Naudojimas: `const ws = await call(api.GET('/workspaces'))`.
 */
export async function call<T>(request: Promise<FetchResult<T>>): Promise<T> {
  let result: FetchResult<T>
  try {
    result = await request
  } catch {
    throw new ApiError(0)
  }

  const { data, error, response } = result
  if (response.ok) return data as T

  const retryAfter = Number(response.headers.get('Retry-After')) || undefined
  const apiError = new ApiError(response.status, isErrorBody(error) ? error : undefined, retryAfter)

  const path = new URL(response.url, window.location.origin).pathname
  if (response.status === 401 && !AUTH_ENDPOINTS.some((re) => re.test(path))) {
    unauthorizedHandler?.()
  }
  throw apiError
}

/** Bet kokios klaidos tekstas, tinkamas rodyti UI. */
export function errorMessage(error: unknown): string {
  if (error instanceof ApiError) return error.message
  return 'Something went wrong. Please try again.'
}
