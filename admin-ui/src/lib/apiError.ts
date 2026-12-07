import { isAxiosError } from 'axios';

/**
 * Why the service refused a request, in words an admin can act on. admin-service answers with
 * `{ error, code }` (or a ProblemDetails `title` from validation). A role refusal (403) has no
 * body and gets its own message. Anything else uses the fallback.
 */
export function apiErrorMessage(error: unknown, fallback: string): string {
  if (isAxiosError<{ title?: string; error?: string }>(error)) {
    const data = error.response?.data;
    if (data?.error) return data.error;
    if (data?.title) return data.title;
    if (error.response?.status === 403) return 'You are not allowed to make this change.';
  }
  return fallback;
}
