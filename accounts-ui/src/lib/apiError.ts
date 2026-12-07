import { isAxiosError } from 'axios';

/**
 * Why the service refused a request, in words a user can act on.
 * accounts-service answers with a ProblemDetails `title`, or with `{ error }` on older endpoints.
 * A role refusal (403) has no body and gets its own message. Anything else uses the fallback.
 */
export function apiErrorMessage(error: unknown, fallback: string): string {
  if (isAxiosError<{ title?: string; error?: string }>(error)) {
    const data = error.response?.data;
    if (data?.title) return data.title;
    if (data?.error) return data.error;
    if (error.response?.status === 403) return 'You are not allowed to make this change.';
  }
  return fallback;
}

/** Whether a request failed with 404. */
export function isNotFound(error: unknown): boolean {
  return isAxiosError(error) && error.response?.status === 404;
}
