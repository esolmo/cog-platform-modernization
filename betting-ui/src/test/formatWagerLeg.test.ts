import { describe, it, expect } from 'vitest'
import { formatDraftLeg, formatQuotedLeg, formatWagerLeg } from '@/lib/formatWagerLeg'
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

  it('shows the leg as picked until a quote arrives', () => {
    expect(formatQuotedLeg({ ...draft, line: 3.5 }, undefined)).toBe('Team B +3.5')
  })
})

describe('formatDraftLeg', () => {
  const draft = {
    gamePeriodId: 1,
    homeTeam: 'Michigan',
    awayTeam: 'Ohio State',
    periodDescription: 'Full Game',
    itemType: 'Spread' as const,
    side: 'Home' as const,
    line: -3.5,
  }

  it('shows a spread with the picked team and its signed points', () => {
    expect(formatDraftLeg(draft)).toBe('Michigan -3.5')
    expect(formatDraftLeg({ ...draft, side: 'Away', line: 3.5 })).toBe('Ohio State +3.5')
  })

  it('shows a total as the side and the total, not a team', () => {
    expect(formatDraftLeg({ ...draft, itemType: 'Total', side: 'Over', line: 45 })).toBe('Over 45')
    expect(formatDraftLeg({ ...draft, itemType: 'Total', side: 'Under', line: 45 })).toBe('Under 45')
    expect(formatDraftLeg({ ...draft, itemType: 'TeamTotal', side: 'Over', line: 21.5 })).toBe('Over 21.5')
  })

  it('shows a moneyline with the picked team and its signed price', () => {
    expect(formatDraftLeg({ ...draft, itemType: 'MoneyLine', side: 'Away', line: 130 })).toBe('Ohio State ML +130')
    expect(formatDraftLeg({ ...draft, itemType: 'MoneyLine', side: 'Home', line: -150 })).toBe('Michigan ML -150')
  })

  it('shows a pick-em spread without a sign', () => {
    expect(formatDraftLeg({ ...draft, line: 0 })).toBe('Michigan 0')
  })
})
