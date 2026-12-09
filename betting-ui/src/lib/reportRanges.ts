'use strict'

import { addDays, addWeeks, startOfDay, startOfWeek } from 'date-fns'

/**
 * The periods the legacy account page reports on (AlDetails "Reporting"): today, this week
 * (from Monday), the last four weeks (this one and the three before) and the last 90 days.
 */
export type ReportRange = 'today' | 'week' | '4w' | '90d'

export const REPORT_RANGE_LABELS: Record<ReportRange, string> = {
  today: 'Today',
  week: 'This week',
  '4w': 'Last 4 weeks',
  '90d': 'Last 90 days',
}

/** When a period starts, in the player's own time; it runs until now. */
export function reportRangeStart(range: ReportRange, now: Date = new Date()): Date {
  switch (range) {
    case 'today':
      return startOfDay(now)
    case 'week':
      return startOfWeek(now, { weekStartsOn: 1 })
    case '4w':
      return addWeeks(startOfWeek(now, { weekStartsOn: 1 }), -3)
    case '90d':
      return addDays(startOfDay(now), -89)
  }
}

/** The period a link asked for, when it is one of the allowed ones; otherwise `fallback`. */
export function parseReportRange<A extends ReportRange, T extends string>(value: string | null, allowed: readonly A[], fallback: T): A | T {
  return allowed.find((range) => range === value) ?? fallback
}
