'use strict'

import type { WagerDraftItem } from '@/stores/wagerDraftStore'
import type { WagerItem, WagerQuoteItem } from '@/types/betting'

/** What formatting a leg reads: a placed leg, or a draft leg at its quoted price. */
export type FormattableLeg = Pick<
  WagerItem,
  'homeTeam' | 'awayTeam' | 'itemType' | 'side' | 'lineAtTimeOfWager' | 'pointsAtTimeOfWager'
>

function signed(value: number): string {
  return value > 0 ? `+${value}` : `${value}`
}

/**
 * One wager leg as the customer got it, e.g. "Team A -3.5 (-110)" or "Over 47.5 (-110)". A
 * teaser leg on a market with no posted price has no price to show: "Team A +2.5".
 * The points are the ones recorded when the wager was accepted (pointsAtTimeOfWager), which is
 * what the leg is graded on, not the game's current line. The spread is stored as the home
 * team's, so an away leg shows it with the opposite sign.
 */
export function formatWagerLeg(item: FormattableLeg): string {
  const price = item.lineAtTimeOfWager === null ? null : `(${signed(item.lineAtTimeOfWager)})`
  const team = item.side === 'Away' ? item.awayTeam : item.homeTeam
  const points = item.pointsAtTimeOfWager

  const parts = ((): (string | null)[] => {
    switch (item.itemType) {
      case 'Spread':
        return [team, points === null ? null : signed(item.side === 'Away' ? -points : points), price]
      case 'Total':
      case 'TeamTotal':
        return [item.side, points === null ? null : `${points}`, price]
      case 'MoneyLine':
        return [team, 'ML', price]
    }
  })()
  return parts.filter((part) => part !== null).join(' ')
}

/**
 * A draft leg as picked, before it is quoted: "Team A -3.5", "Over 47.5", "Team A ML +130".
 * A draft's line is the picked side's points (spread), the total, or the price (moneyline).
 */
export function formatDraftLeg(draft: WagerDraftItem): string {
  const team = draft.side === 'Away' ? draft.awayTeam : draft.homeTeam
  switch (draft.itemType) {
    case 'Spread':
      return `${team} ${signed(draft.line)}`
    case 'Total':
    case 'TeamTotal':
      return `${draft.side} ${draft.line}`
    case 'MoneyLine':
      return `${team} ML ${signed(draft.line)}`
  }
}

/**
 * A draft leg at the price the server quoted for this customer (its agent's shade included).
 * Until a quote arrives it shows the leg as picked.
 */
export function formatQuotedLeg(draft: WagerDraftItem, quoted: WagerQuoteItem | undefined): string {
  if (quoted === undefined) return formatDraftLeg(draft)
  return formatWagerLeg({
    homeTeam: draft.homeTeam,
    awayTeam: draft.awayTeam,
    itemType: draft.itemType,
    side: draft.side,
    // A quoted leg without a price (an unpriced teaser leg) shows none, not the draft's.
    lineAtTimeOfWager: quoted.lineAtTimeOfWager,
    pointsAtTimeOfWager: quoted.pointsAtTimeOfWager,
  })
}
