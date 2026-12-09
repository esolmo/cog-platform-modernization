import { addDays, addWeeks, format, parseISO, startOfWeek } from 'date-fns';

/** A Monday-to-Sunday week in the user's own time: 0 is this week, -1 the one before. */
export interface Week {
  start: Date;
  /** The next Monday (exclusive). */
  end: Date;
}

export function weekAt(offset: number, now: Date = new Date()): Week {
  const start = addWeeks(startOfWeek(now, { weekStartsOn: 1 }), offset);
  return { start, end: addWeeks(start, 1) };
}

/** "Dec 7 – Dec 13, 2026". */
export function weekLabel({ start, end }: Week): string {
  return `${format(start, 'MMM d')} – ${format(addDays(end, -1), 'MMM d, yyyy')}`;
}

/** The user's IANA time zone, which the report's days are counted in. */
export function userTimeZone(): string {
  return Intl.DateTimeFormat().resolvedOptions().timeZone;
}

/** A report day ("2026-12-07") as the local day it names: its start and the next day's. */
export function localDay(value: string): Week {
  const start = parseISO(value);
  return { start, end: addDays(start, 1) };
}
