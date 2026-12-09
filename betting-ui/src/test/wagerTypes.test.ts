// @vitest-environment node
import { describe, it, expect } from 'vitest'
import { betTypeHint } from '@/lib/wagerTypes'
import type { WagerLimits } from '@/types/account'

const LIMITS: WagerLimits = {
  customerId: 1, maxStraightWager: 500, maxParlayWager: 200, maxParlayPayout: 10_000, maxTeaserWager: 150,
  maxIfBetWager: 300, maxParlayLegs: 6, minimumWager: 5,
}
const NO_LIMITS: WagerLimits = {
  ...LIMITS, maxStraightWager: 0, maxParlayWager: 0, maxParlayPayout: 0, maxTeaserWager: 0, maxIfBetWager: 0, maxParlayLegs: 0,
}

describe('betTypeHint', () => {
  it.each([
    ['Straight', 'Each pick is its own bet. Max $500.00 a bet.'],
    ['Parlay', 'Pick 2 to 6 plays; every one must win. Max $200.00 a bet. Payout up to $10,000.00.'],
    ['Teaser', 'Pick spreads and totals, then choose the teaser on the slip. Max $150.00 a bet.'],
    ['IfBet', 'Plays run in the order picked; a loss ends the chain. Max $300.00 a bet.'],
    ['Reverse', 'Pick 2 or more plays; every pair runs both ways as an if-bet. Max $300.00 a bet.'],
    ['ActionReverse', 'Pick 2 or more plays; every pair runs both ways as an if-bet. Max $300.00 a bet.'],
  ] as const)('explains a %s with its maximum', (type, hint) => {
    expect(betTypeHint(type, LIMITS)).toBe(hint)
  })

  it('leaves out the maximums that are 0 (no limit)', () => {
    expect(betTypeHint('Straight', NO_LIMITS)).toBe('Each pick is its own bet.')
    expect(betTypeHint('Parlay', NO_LIMITS)).toBe('Pick 2 or more plays; every one must win.')
  })

  it('explains the bet without limits before they are read', () => {
    expect(betTypeHint('Parlay', undefined)).toBe('Pick 2 or more plays; every one must win.')
    expect(betTypeHint('Teaser', undefined)).toBe('Pick spreads and totals, then choose the teaser on the slip.')
  })
})
