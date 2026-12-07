'use strict'

import { isAxiosError } from 'axios'

/**
 * The service's reason for refusing a request: the ProblemDetails title betting-service answers
 * with (older endpoints sent { error }), else the fallback.
 */
export function apiErrorMessage(error: unknown, fallback: string): string {
  if (isAxiosError<{ title?: string; error?: string }>(error)) {
    const data = error.response?.data
    if (data?.title) return data.title
    if (data?.error) return data.error
  }
  return fallback
}
