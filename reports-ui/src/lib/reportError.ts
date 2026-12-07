import { isAxiosError } from 'axios';

/** What to show when a report cannot be read; a 403 is the caller's scope, not a failure. */
export function reportErrorMessage(error: unknown, fallback: string): string {
  if (isAxiosError(error) && error.response?.status === 403) {
    return 'You may not view this report: agents see their own agents, customers and login only.';
  }
  return fallback;
}
