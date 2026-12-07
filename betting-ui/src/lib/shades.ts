import { isAxiosError } from 'axios'
import type { LineSet, LineShade } from '@/types/betting'

/** The shade form's text fields (blank: no adjustment). */
export interface ShadeEntry {
  spread: string
  homeMoneyLine: string
  awayMoneyLine: string
  total: string
}

/** Largest shades betting-service accepts (ApplyShadeRequestValidator). */
export const MAX_SHADE_POINTS = 10
export const MAX_SHADE_CENTS = 100

export const EMPTY_SHADE: ShadeEntry = { spread: '', homeMoneyLine: '', awayMoneyLine: '', total: '' }

export function toShadeEntry(shade: LineShade | null): ShadeEntry {
  const text = (value: number | null | undefined): string => (value === null || value === undefined ? '' : String(value))
  return shade
    ? {
        spread: text(shade.spreadAdjustment),
        homeMoneyLine: text(shade.homeMoneyLineAdjustment),
        awayMoneyLine: text(shade.awayMoneyLineAdjustment),
        total: text(shade.totalAdjustment),
      }
    : EMPTY_SHADE
}

function parse(text: string): number | null | undefined {
  const trimmed = text.trim()
  if (trimmed === '') return null
  const value = Number(trimmed)
  return Number.isFinite(value) ? value : undefined
}

/** The shade to send, or what is wrong with the entry. */
export function toShadeRequest(agentId: number, entry: ShadeEntry): LineShade | string {
  const spread = parse(entry.spread)
  const total = parse(entry.total)
  const home = parse(entry.homeMoneyLine)
  const away = parse(entry.awayMoneyLine)
  const halfPoints = (v: number | null | undefined) =>
    v === null || (v !== undefined && Number.isInteger(v * 2) && Math.abs(v) <= MAX_SHADE_POINTS)
  const wholeCents = (v: number | null | undefined) =>
    v === null || (v !== undefined && Number.isInteger(v) && Math.abs(v) <= MAX_SHADE_CENTS)

  if (!halfPoints(spread)) return `The spread shade must be in half points, at most ${MAX_SHADE_POINTS}.`
  if (!halfPoints(total)) return `The total shade must be in half points, at most ${MAX_SHADE_POINTS}.`
  if (!wholeCents(home) || !wholeCents(away)) return `Moneyline shades must be whole cents, at most ${MAX_SHADE_CENTS}.`
  if (spread === null && total === null && home === null && away === null) return 'Enter at least one adjustment.'
  return {
    agentId,
    spreadAdjustment: spread ?? null,
    homeMoneyLineAdjustment: home ?? null,
    awayMoneyLineAdjustment: away ?? null,
    totalAdjustment: total ?? null,
  }
}

/** What to show when a shade cannot be read or changed. */
export function shadeErrorMessage(error: unknown): string {
  if (isAxiosError<{ title?: string }>(error)) {
    const status = error.response?.status
    if (status === 403) return 'You may shade only your own agent and the agents below it.'
    if (status === 503) return 'Agents cannot be checked right now; please retry.'
    if (error.response?.data?.title) return error.response.data.title
  }
  return 'The shade could not be changed; please retry.'
}

const signed = (value: number): string => (value > 0 ? `+${value}` : String(value))

/** "-3.5 · -150/+130 · 47.5": spread, moneylines and total, as offered. */
export function describeLines(lines: LineSet | null | undefined): string {
  if (!lines) return 'No lines posted'
  const parts = [
    lines.offeringSpread && lines.spread !== null ? `Spread ${signed(lines.spread)}` : null,
    lines.offeringMoneyLine && lines.homeMoneyLine !== null && lines.awayMoneyLine !== null
      ? `ML ${signed(lines.homeMoneyLine)}/${signed(lines.awayMoneyLine)}`
      : null,
    lines.offeringTotal && lines.total !== null ? `Total ${lines.total}` : null,
  ].filter((p): p is string => p !== null)
  return parts.length > 0 ? parts.join(' · ') : 'No lines offered'
}
