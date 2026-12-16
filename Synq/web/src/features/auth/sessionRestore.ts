import { isRetryable } from '../../realtime/sendQueue'
import type { AuthState } from './authContext'

export function stateAfterFailedRestore(error: unknown): AuthState {
  return { status: isRetryable(error) ? 'unreachable' : 'anonymous', user: null }
}
