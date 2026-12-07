'use strict'

import { isAxiosError } from 'axios'

/**
 * The service's reason for refusing a request: the ProblemDetails title betting-service answers
 * with (older endpoints sent { error }). A role refusal (403) has no body, so it gets its own message;
 * anything else falls back.
 */
export function apiErrorMessage(error: unknown, fallback: string): string {
  if (isAxiosError<{ title?: string; error?: string }>(error)) {
    const data = error.response?.data
    if (data?.title) return data.title
    if (data?.error) return data.error
    if (error.response?.status === 403) return 'You are not allowed to make this change.'
  }
  return fallback
}

/** Whether a request failed with 404. */
export function isNotFound(error: unknown): boolean {
  return isAxiosError(error) && error.response?.status === 404
}
