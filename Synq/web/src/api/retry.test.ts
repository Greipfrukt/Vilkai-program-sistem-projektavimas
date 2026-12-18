import { describe, expect, it } from 'vitest'
import { ApiError } from './client'
import { NEW_CONVERSATION_RETRIES, newConversationRetryDelay, retryNewConversation, retryQuery } from './retry'

describe('retryQuery', () => {
  it('retries server and network errors twice', () => {
    expect([0, 1, 2].map((count) => retryQuery(count, new ApiError(503)))).toEqual([true, true, false])
    expect(retryQuery(0, new ApiError(0))).toBe(true)
  })

  it('never retries final answers', () => {
    expect([401, 403, 404, 422].some((status) => retryQuery(0, new ApiError(status)))).toBe(false)
  })
})

describe('retryNewConversation', () => {
  it('waits for a conversation that is not known yet, but not forever', () => {
    const notFound = new ApiError(404)
    expect(retryNewConversation(0, notFound)).toBe(true)
    expect(retryNewConversation(NEW_CONVERSATION_RETRIES - 1, notFound)).toBe(true)
    expect(retryNewConversation(NEW_CONVERSATION_RETRIES, notFound)).toBe(false)
  })

  it('treats other errors like any query', () => {
    expect(retryNewConversation(0, new ApiError(403))).toBe(false)
    expect(retryNewConversation(2, new ApiError(503))).toBe(false)
  })

  it('retries a missing conversation quickly', () => {
    const delays = [0, 1, 2, 3, 4].map((count) => newConversationRetryDelay(count, new ApiError(404)))
    expect(delays).toEqual([250, 500, 1000, 2000, 2000])
    expect(newConversationRetryDelay(0, new ApiError(503))).toBe(1000)
  })
})
