'use strict'

import { z } from 'zod'

/**
 * The line values betting-service accepts (LineRules): American prices are +100 and above or
 * -100 and below; spreads and totals move in half points.
 */
export const MAX_AMERICAN_PRICE = 100_000

const isHalfPoints = (value: number): boolean => Number.isInteger(value * 2)

export const americanPrice = z.coerce
  .number()
  .refine((v) => Math.abs(v) >= 100 && Math.abs(v) <= MAX_AMERICAN_PRICE, 'Prices are +100 or more, or -100 or less')

export const spreadPoints = z.coerce
  .number()
  .refine((v) => isHalfPoints(v) && Math.abs(v) <= 100, 'Spreads move in half points (at most 100)')

export const totalPoints = z.coerce
  .number()
  .refine((v) => v > 0 && v <= 1_000 && isHalfPoints(v), 'Totals are above 0, in half points')

export const spreadSchema = z.object({ spread: spreadPoints, juice: americanPrice })
export const moneyLineSchema = z.object({ homeMoneyLine: americanPrice, awayMoneyLine: americanPrice })
export const totalSchema = z.object({ total: totalPoints, overJuice: americanPrice, underJuice: americanPrice })

/** The first message among a form's field errors, if any. */
export function firstErrorMessage(errors: Record<string, { message?: string } | undefined>): string | undefined {
  return Object.values(errors).find((e) => e?.message)?.message
}
