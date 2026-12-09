'use strict'

import { money } from '@/lib/money'
import type { WagerLimits } from '@/types/account'
import type { Wager, WagerStatus, WagerType } from '@/types/betting'

/** The wager types that can be placed, in the order the slip offers them. */
export const PLACEABLE_WAGER_TYPES = ['Straight', 'Parlay', 'Teaser', 'IfBet', 'Reverse', 'ActionReverse'] as const
export type PlaceableWagerType = (typeof PLACEABLE_WAGER_TYPES)[number]

/** The wager types as bettors read them. */
export const WAGER_TYPE_LABELS: Record<WagerType, string> = {
  Straight: 'Straight',
  Parlay: 'Parlay',
  Teaser: 'Teaser',
  IfBet: 'If Bet',
  Reverse: 'Reverse',
  ActionReverse: 'Action Reverse',
}

export const WAGER_STATUS_LABELS: Record<WagerStatus, string> = {
  Pending: 'Open',
  Won: 'Won',
  Lost: 'Lost',
  Push: 'Push',
  Cancelled: 'Cancelled',
  NoAction: 'No Action',
}

/**
 * What a settled wager did to the balance: the payout (stake included) less the stake. A loss
 * with no recorded payout lost its stake; open, cancelled and no-action wagers come to nothing.
 */
export function wagerNet(wager: Pick<Wager, 'status' | 'riskAmount' | 'actualPayout'>): number {
  if (wager.status === 'Pending' || wager.status === 'Cancelled') return 0
  if (wager.actualPayout !== null) return wager.actualPayout - wager.riskAmount
  return wager.status === 'Lost' ? -wager.riskAmount : 0
}

/** "Max $500 a bet", or nothing when the maximum is 0 (no limit). */
function maxBet(amount: number): string {
  return amount > 0 ? ` Max ${money(amount)} a bet.` : ''
}

/**
 * How a bet type is played, read before any pick (the legacy site's Straights / Parlays / Teasers
 * menu), with the player's own maximums when they are known.
 */
export function betTypeHint(type: WagerType, limits: WagerLimits | undefined): string {
  switch (type) {
    case 'Straight':
      return `Each pick is its own bet.${limits ? maxBet(limits.maxStraightWager) : ''}`
    case 'Parlay': {
      const legs = limits && limits.maxParlayLegs > 0 ? `2 to ${limits.maxParlayLegs}` : '2 or more'
      const payout = limits && limits.maxParlayPayout > 0 ? ` Payout up to ${money(limits.maxParlayPayout)}.` : ''
      return `Pick ${legs} plays; every one must win.${limits ? maxBet(limits.maxParlayWager) : ''}${payout}`
    }
    case 'Teaser':
      return `Pick spreads and totals, then choose the teaser on the slip.${limits ? maxBet(limits.maxTeaserWager) : ''}`
    case 'IfBet':
      return `Plays run in the order picked; a loss ends the chain.${limits ? maxBet(limits.maxIfBetWager) : ''}`
    case 'Reverse':
    case 'ActionReverse':
      return `Pick 2 or more plays; every pair runs both ways as an if-bet.${limits ? maxBet(limits.maxIfBetWager) : ''}`
  }
}
