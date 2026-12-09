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

/** One side of a market on the position report. */
export interface SidePosition {
  side: WagerSide;
  straightCount: number;
  straightRisk: number;
  /** What the straights on this side would win: the agent pays it if this side wins. */
  straightToWin: number;
  /** The agent's result on this market's straights if this side wins: positive is a win for the agent. */
  agentIfWins: number;
  parlayLegs: number;
  teaserLegs: number;
  ifBetLegs: number;
}

export interface MarketPosition { itemType: WagerItemType; sides: SidePosition[] }

export interface PeriodPosition { periodId: number; description: string; periodNumber: number; markets: MarketPosition[] }

export interface GamePosition {
  gameId: number;
  sportName: string;
  gameDate: string;
  rotationNumber: string | null;
  homeTeam: string;
  awayTeam: string;
  status: 'Upcoming' | 'InProgress' | 'Final' | 'Postponed' | 'Cancelled';
  periods: PeriodPosition[];
}

/** The agent's position on games with open bets (betting-service GET /api/agent-reports/position). */
export interface Position { games: GamePosition[]; openBets: number; totalRisk: number }

export interface Sport { id: number; name: string; code: string; isActive: boolean; displayOrder: number }
