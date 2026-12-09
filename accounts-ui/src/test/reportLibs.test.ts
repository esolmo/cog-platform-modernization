import { describe, it, expect } from 'vitest';
import { localDay, userTimeZone, weekAt, weekLabel } from '../lib/weeks';
import { formatLeg, wagerNet } from '../lib/wagerLeg';
import type { SettledWagerItem } from '../types/reports';

describe('weeks', () => {
  it('starts a week on the Monday, this week or earlier ones', () => {
    const wednesday = new Date(2026, 11, 9, 15, 0);

    expect(weekAt(0, wednesday)).toEqual({ start: new Date(2026, 11, 7), end: new Date(2026, 11, 14) });
    expect(weekAt(-1, wednesday).start).toEqual(new Date(2026, 10, 30));
    expect(weekAt(0, new Date(2026, 11, 13, 23, 0)).start).toEqual(new Date(2026, 11, 7));
  });

  it('names a week by its Monday and Sunday', () => {
    expect(weekLabel(weekAt(0, new Date(2026, 11, 9)))).toBe('Dec 7 – Dec 13, 2026');
  });

  it("reads a report day as that local day, and knows the user's zone", () => {
    expect(localDay('2026-12-07')).toEqual({ start: new Date(2026, 11, 7), end: new Date(2026, 11, 8) });
    expect(userTimeZone()).toBe(Intl.DateTimeFormat().resolvedOptions().timeZone);
  });
});

describe('wagerLeg', () => {
  const leg = (overrides: Partial<SettledWagerItem>): SettledWagerItem => ({
    id: 1, homeTeam: 'Bills', awayTeam: 'Dolphins', periodDescription: 'Game', itemType: 'Spread', side: 'Home',
    lineAtTimeOfWager: -110, pointsAtTimeOfWager: -3, ...overrides,
  });

  it.each([
    [leg({}), 'Bills -3 (-110)'],
    [leg({ side: 'Away' }), 'Dolphins +3 (-110)'],
    [leg({ itemType: 'MoneyLine', side: 'Away', lineAtTimeOfWager: 140, pointsAtTimeOfWager: null }), 'Dolphins ML (+140)'],
    [leg({ itemType: 'Total', side: 'Over', pointsAtTimeOfWager: 47.5 }), 'Over 47.5 (-110)'],
    [leg({ lineAtTimeOfWager: null, pointsAtTimeOfWager: null }), 'Bills'],
  ])('formats %o as %s', (item, text) => {
    expect(formatLeg(item)).toBe(text);
  });

  it('nets a graded wager: payout less stake, a lost stake when nothing was paid', () => {
    expect(wagerNet({ status: 'Won', riskAmount: 110, actualPayout: 210 })).toBe(100);
    expect(wagerNet({ status: 'Lost', riskAmount: 50, actualPayout: null })).toBe(-50);
    expect(wagerNet({ status: 'Push', riskAmount: 30, actualPayout: null })).toBe(0);
  });
});
