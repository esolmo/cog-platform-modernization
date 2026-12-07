import { describe, it, expect } from 'vitest'
import { americanPrice, firstErrorMessage, moneyLineSchema, spreadSchema, totalSchema } from '@/lib/lineRules'

describe('line rules (mirror betting-service LineRules)', () => {
  it.each([-110, -100, 100, 250, '-120'])('accepts the American price %j', (price) => {
    expect(americanPrice.safeParse(price).success).toBe(true)
  })

  it.each([0, -50, 99, 100_001])('refuses %j, which is no American price', (price) => {
    expect(americanPrice.safeParse(price).success).toBe(false)
  })

  it('spreads move in half points; a pick\'em is a spread', () => {
    expect(spreadSchema.safeParse({ spread: '-3.5', juice: '-110' }).success).toBe(true)
    expect(spreadSchema.safeParse({ spread: 0, juice: -110 }).success).toBe(true)
    expect(spreadSchema.safeParse({ spread: -3.25, juice: -110 }).success).toBe(false)
  })

  it('moneylines need two real prices', () => {
    expect(moneyLineSchema.safeParse({ homeMoneyLine: -125, awayMoneyLine: 105 }).success).toBe(true)
    expect(moneyLineSchema.safeParse({ homeMoneyLine: 0, awayMoneyLine: 0 }).success).toBe(false)
  })

  it('totals are positive half points', () => {
    expect(totalSchema.safeParse({ total: 44.5, overJuice: -110, underJuice: -110 }).success).toBe(true)
    expect(totalSchema.safeParse({ total: 0, overJuice: -110, underJuice: -110 }).success).toBe(false)
  })

  it('firstErrorMessage picks the first field message', () => {
    expect(firstErrorMessage({ a: undefined, b: { message: 'bad' } })).toBe('bad')
    expect(firstErrorMessage({})).toBeUndefined()
  })
})
