'use strict'

import axios from 'axios'

/**
 * The service's reason for refusing a request: casino-service answers { error, code }, and
 * ProblemDetails (title) for a login that is not a customer's. Anything else gets the fallback.
 */
export function apiErrorMessage(error: unknown, fallback: string): string {
  if (axios.isAxiosError<{ error?: string; title?: string }>(error)) {
    const data = error.response?.data
    if (data?.error) return data.error
    if (data?.title) return data.title
  }
  return fallback
}
