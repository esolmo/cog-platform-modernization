import { describe, it, expect } from 'vitest'
import { AxiosError, AxiosHeaders } from 'axios'
import { apiErrorMessage } from '@/lib/apiError'

function refused(status: number, data: unknown): AxiosError {
  const headers = new AxiosHeaders()
  return new AxiosError('Request failed', 'ERR_BAD_REQUEST', { headers }, null, {
    status, statusText: '', headers, config: { headers }, data,
  })
}

describe('apiErrorMessage', () => {
  it('shows the ProblemDetails title the service answers with', () => {
    const error = refused(409, { title: 'Cannot add periods to a Final or Cancelled game.', detail: 'INVALID_STATE' })
    expect(apiErrorMessage(error, 'fallback')).toBe('Cannot add periods to a Final or Cancelled game.')
  })

  it('reads the older { error } body', () => {
    expect(apiErrorMessage(refused(400, { error: 'Bad sport' }), 'fallback')).toBe('Bad sport')
  })

  it('names a role refusal, which has no body', () => {
    expect(apiErrorMessage(refused(403, ''), 'fallback')).toBe('You are not allowed to make this change.')
  })

  it('falls back when there is no message', () => {
    expect(apiErrorMessage(refused(500, ''), 'fallback')).toBe('fallback')
    expect(apiErrorMessage(new Error('network'), 'fallback')).toBe('fallback')
  })
})
