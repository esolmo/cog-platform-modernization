import { isAxiosError } from 'axios'
import type { PeriodScore } from '@/types/betting'

export interface PeriodEntry {
  home: string
  away: string
  noAction: boolean
}

/** The service's message for a refused grading (ProblemDetails title or { error }), else a generic one. */
export function gradeErrorMessage(error: unknown): string {
  if (isAxiosError<{ title?: string; error?: string }>(error)) {
    const data = error.response?.data
    if (data?.title) return data.title
    if (data?.error) return data.error
  }
  return 'Grading failed; please retry.'
}

/** Period scores to send: periods left blank are not sent (the service names any it still needs). */
export function toPeriodScores(entries: Record<number, PeriodEntry>): PeriodScore[] | string {
  const scores: PeriodScore[] = []
  for (const [periodId, entry] of Object.entries(entries)) {
    if (entry.noAction) {
      scores.push({ periodId: Number(periodId), noAction: true })
      continue
    }
    if (entry.home.trim() === '' && entry.away.trim() === '') continue
    const home = Number(entry.home)
    const away = Number(entry.away)
    if (!/^\d+$/.test(entry.home.trim()) || !/^\d+$/.test(entry.away.trim()))
      return 'Scores must be whole numbers, both teams, 0 or more.'
    scores.push({ periodId: Number(periodId), homeScore: home, awayScore: away, noAction: false })
  }
  return scores.length > 0 ? scores : 'Enter the final score of at least one period.'
}
