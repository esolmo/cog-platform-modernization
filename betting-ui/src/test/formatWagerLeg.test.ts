import { describe, it, expect } from 'vitest'
import { formatQuotedLeg, formatWagerLeg } from '@/lib/formatWagerLeg'
import type { WagerItem } from '@/types/betting'

function leg(overrides: Partial<WagerItem>): WagerItem {
  return {
    id: 1,
    gamePeriodId: 1,
    legNumber: 1,
    homeTeam: 'Team A',
    awayTeam: 'Team B',
    periodDescription: 'Full Game',
    itemType: 'Spread',
    side: 'Home',
    lineAtTimeOfWager: -110,
    pointsAtTimeOfWager: -3.5,
    riskAmount: null,
    winAmount: null,
    status: 'Pending',
    ...overrides,
  }
}

describe('formatWagerLeg', () => {
  it('shows the home spread as recorded', () => {
    expect(formatWagerLeg(leg({}))).toBe('Team A -3.5 (-110)')
  })

  it('shows the away spread with the opposite sign of the stored home spread', () => {
    expect(formatWagerLeg(leg({ side: 'Away' }))).toBe('Team B +3.5 (-110)')
  })

  it('shows totals with the side and the total', () => {
    expect(formatWagerLeg(leg({ itemType: 'Total', side: 'Over', pointsAtTimeOfWager: 47.5 }))).toBe(
      'Over 47.5 (-110)',
    )
  })

  it('shows moneylines without points and with a signed price', () => {
    expect(
      formatWagerLeg(leg({ itemType: 'MoneyLine', side: 'Away', lineAtTimeOfWager: 130, pointsAtTimeOfWager: null })),
    ).toBe('Team B ML (+130)')
  })

  it('leaves the points out when none were recorded', () => {
    expect(formatWagerLeg(leg({ pointsAtTimeOfWager: null }))).toBe('Team A (-110)')
  })

  it('leaves the price out of a teaser leg accepted without one', () => {
    expect(formatWagerLeg(leg({ lineAtTimeOfWager: null, pointsAtTimeOfWager: 2.5 }))).toBe('Team A +2.5')
    expect(formatWagerLeg(leg({ itemType: 'Total', side: 'Under', lineAtTimeOfWager: null, pointsAtTimeOfWager: 46 }))).toBe(
      'Under 46',
    )
  })
})

describe('formatQuotedLeg', () => {
  const draft = {
    gamePeriodId: 1,
    homeTeam: 'Team A',
    awayTeam: 'Team B',
    periodDescription: 'Full Game',
    itemType: 'Spread' as const,
    side: 'Away' as const,
    line: -110,
  }

  it('uses the quoted price and points', () => {
    expect(
      formatQuotedLeg(draft, { gamePeriodId: 1, itemType: 'Spread', side: 'Away', lineAtTimeOfWager: -115, pointsAtTimeOfWager: -4, riskAmount: null, winAmount: null }),
    ).toBe('Team B +4 (-115)')
  })

  it('shows no price when the quote has none', () => {
    expect(
      formatQuotedLeg(draft, { gamePeriodId: 1, itemType: 'Spread', side: 'Away', lineAtTimeOfWager: null, pointsAtTimeOfWager: -10, riskAmount: null, winAmount: null }),
    ).toBe('Team B +10')
  })

  it('shows the posted price until a quote arrives', () => {
    expect(formatQuotedLeg(draft, undefined)).toBe('Team B (-110)')
  })
})
