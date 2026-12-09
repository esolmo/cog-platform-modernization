import type { SettledWager, SettledWagerItem } from '../types/reports';

const signed = (n: number) => (n > 0 ? `+${n}` : `${n}`);

/**
 * A leg as bet: "Bills -3 (-110)", "Over 47.5 (-110)", "Dolphins ML (+140)". The spread is
 * kept as the home team's, so an away leg shows it with the opposite sign.
 */
export function formatLeg(item: SettledWagerItem): string {
  const price = item.lineAtTimeOfWager === null ? null : `(${signed(item.lineAtTimeOfWager)})`;
  const team = item.side === 'Away' ? item.awayTeam : item.homeTeam;
  const points = item.pointsAtTimeOfWager;
  const parts =
    item.itemType === 'Spread'
      ? [team, points === null ? null : signed(item.side === 'Away' ? -points : points), price]
      : item.itemType === 'MoneyLine'
        ? [team, 'ML', price]
        : [item.side, points === null ? null : `${points}`, price];
  return parts.filter((part) => part !== null).join(' ');
}

/** What a graded wager did to the player: the payout (stake included) less the stake. */
export function wagerNet(wager: Pick<SettledWager, 'status' | 'riskAmount' | 'actualPayout'>): number {
  if (wager.actualPayout !== null) return wager.actualPayout - wager.riskAmount;
  return wager.status === 'Lost' ? -wager.riskAmount : 0;
}
