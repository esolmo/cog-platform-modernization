'use strict'

import type { WagerItem } from '@/types/betting'

function signed(value: number): string {
  return value > 0 ? `+${value}` : `${value}`
}

/**
 * One wager leg as the customer got it, e.g. "Team A -3.5 (-110)" or "Over 47.5 (-110)".
 * The points are the ones recorded when the wager was accepted (pointsAtTimeOfWager), which is
 * what the leg is graded on, not the game's current line. The spread is stored as the home
 * team's, so an away leg shows it with the opposite sign.
 */
export function formatWagerLeg(item: WagerItem): string {
  const price = `(${signed(item.lineAtTimeOfWager)})`
  const team = item.side === 'Away' ? item.awayTeam : item.homeTeam
  const points = item.pointsAtTimeOfWager

  switch (item.itemType) {
    case 'Spread':
      if (points === null) return `${team} ${price}`
      return `${team} ${signed(item.side === 'Away' ? -points : points)} ${price}`
    case 'Total':
    case 'TeamTotal':
      return points === null ? `${item.side} ${price}` : `${item.side} ${points} ${price}`
    case 'MoneyLine':
      return `${team} ML ${price}`
  }
}
