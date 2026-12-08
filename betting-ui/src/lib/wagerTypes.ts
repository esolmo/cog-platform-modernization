'use strict'

import type { Wager, WagerStatus, WagerType } from '@/types/betting'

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
