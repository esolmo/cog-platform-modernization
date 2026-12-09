import { bettingClient } from './client';
import type { PagedResult } from '../types/accounts';
import type { Position, SettledWager, Sport, WeeklyFigures } from '../types/reports';

export interface WeeklyFiguresQuery {
  from: Date;
  to: Date;
  /** IANA time zone the days are counted in. */
  timeZone: string;
  /** One agent's own players; omitted, an agent gets its whole subtree. */
  agentId?: number;
}

/** What each player won or lost per day (legacy Weekly Figures). */
export const getWeeklyFigures = ({ from, to, timeZone, agentId }: WeeklyFiguresQuery) =>
  bettingClient
    .get<WeeklyFigures>('/agent-reports/weekly-figures', {
      params: { from: from.toISOString(), to: to.toISOString(), timeZone, ...(agentId === undefined ? {} : { agentId }) },
    })
    .then((r) => r.data);

/** A customer's bets graded in [from, to), newest first (the bets behind a day's figure). */
export const getSettledWagers = (customerId: number, from: Date, to: Date) =>
  bettingClient
    .get<PagedResult<SettledWager>>('/wagers', {
      params: { customerId, status: 'Settled', from: from.toISOString(), to: to.toISOString(), page: 1, pageSize: 200 },
    })
    .then((r) => r.data);

export interface PositionQuery {
  /** That agent and the agents under it; omitted, the caller's whole subtree. */
  agentId?: number;
  sportTypeId?: number;
}

/** The position on every game with open bets (legacy Agent Position by game). */
export const getPosition = ({ agentId, sportTypeId }: PositionQuery = {}) =>
  bettingClient
    .get<Position>('/agent-reports/position', {
      params: { ...(agentId === undefined ? {} : { agentId }), ...(sportTypeId === undefined ? {} : { sportTypeId }) },
    })
    .then((r) => r.data);

/** The active sports, for the report filters. */
export const getSports = () => bettingClient.get<Sport[]>('/games/sports').then((r) => r.data);
