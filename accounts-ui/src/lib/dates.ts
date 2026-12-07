import { format, parseISO } from 'date-fns';

/** A date as yyyy-MM-dd in the user's own time zone (toISOString would give the UTC day). */
export function localIsoDate(date: Date): string {
  return format(date, 'yyyy-MM-dd');
}

/** The coming Sunday (today when it is Sunday): a settlement week ends on Sunday. */
export function nextSundayIso(now: Date = new Date()): string {
  const date = new Date(now);
  date.setDate(date.getDate() + ((7 - date.getDay()) % 7));
  return localIsoDate(date);
}

/** The Monday that starts the current week. */
export function mondayOfWeekIso(now: Date = new Date()): string {
  const date = new Date(now);
  date.setDate(date.getDate() - ((date.getDay() + 6) % 7));
  return localIsoDate(date);
}

/**
 * "Dec 6, 2026". A date-only value ("2026-12-06") is that calendar day wherever the user is:
 * new Date("2026-12-06") would read it as UTC midnight, the day before west of Greenwich.
 */
export function formatDay(value: string): string {
  return parseISO(value).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' });
}
