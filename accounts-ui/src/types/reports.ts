/** One player's week (betting-service GET /api/agent-reports/weekly-figures). */
export interface PlayerFigures {
  customerId: number;
  loginName: string;
  agentId: number;
  /** The player's result on each day of WeeklyFigures.days: positive when the player won. */
  days: number[];
  total: number;
  settledCount: number;
  /** What the player's open bets risk now. */
  pendingRisk: number;
  pendingCount: number;
}

/** An agent's weekly figures (legacy Weekly Figures, AgICCustDailyFigure.asp). */
export interface WeeklyFigures {
  from: string;
  to: string;
  timeZone: string;
  /** Local dates, "2026-12-07". */
  days: string[];
  players: PlayerFigures[];
  dayTotals: number[];
  total: number;
  pendingRisk: number;
}

export type WagerItemType = 'Spread' | 'MoneyLine' | 'Total' | 'TeamTotal';
export type WagerSide = 'Home' | 'Away' | 'Over' | 'Under';

export interface SettledWagerItem {
  id: number;
  homeTeam: string;
  awayTeam: string;
  periodDescription: string;
  itemType: WagerItemType;
  side: WagerSide;
  lineAtTimeOfWager: number | null;
  pointsAtTimeOfWager: number | null;
}

/** A graded wager, as betting-service lists a customer's settled wagers. */
export interface SettledWager {
  id: number;
  wagerType: 'Straight' | 'Parlay' | 'Teaser' | 'IfBet' | 'Reverse' | 'ActionReverse';
  status: 'Pending' | 'Won' | 'Lost' | 'Push' | 'Cancelled' | 'NoAction';
  riskAmount: number;
  winAmount: number;
  actualPayout: number | null;
  ticketNumber: string | null;
  gradedAt: string | null;
  items: SettledWagerItem[];
}
