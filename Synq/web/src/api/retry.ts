import { ApiError } from './client'

const FINAL_STATUSES = [401, 403, 404, 422]

export const NEW_CONVERSATION_RETRIES = 5

function isNotFound(error: unknown): boolean {
  return error instanceof ApiError && error.status === 404
}

export function retryQuery(failureCount: number, error: unknown): boolean {
  return failureCount < 2 && !(error instanceof ApiError && FINAL_STATUSES.includes(error.status))
}

export function retryNewConversation(failureCount: number, error: unknown): boolean {
  return isNotFound(error) ? failureCount < NEW_CONVERSATION_RETRIES : retryQuery(failureCount, error)
}

export function newConversationRetryDelay(failureCount: number, error: unknown): number {
  return isNotFound(error) ? Math.min(250 * 2 ** failureCount, 2000) : 1000 * 2 ** failureCount
}
