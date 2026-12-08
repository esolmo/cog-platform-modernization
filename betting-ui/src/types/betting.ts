'use strict'

export type WagerType = 'Straight' | 'Parlay' | 'Teaser' | 'IfBet' | 'Reverse' | 'ActionReverse'
export type WagerStatus = 'Pending' | 'Won' | 'Lost' | 'Push' | 'Cancelled' | 'NoAction'
export type WagerItemType = 'Spread' | 'MoneyLine' | 'Total' | 'TeamTotal'
export type WagerSide = 'Home' | 'Away' | 'Over' | 'Under'
export type GameStatus = 'Upcoming' | 'InProgress' | 'Final' | 'Postponed' | 'Cancelled'
/** How a teaser leg landing exactly on its teased number is graded. */
export type TeaserTieRule = 'Push' | 'Win' | 'Loss'

/** GET /teasers: a teaser customers can be offered. */
export interface Teaser {
  id: number
  name: string
  description: string | null
  ties: TeaserTieRule
  minPicks: number
  maxPicks: number
  isSuspended: boolean
  /** Offered to customers without a teaser list of their own. */
  isBaseOffering: boolean
  sportRules: { sportTypeId: number; itemType: WagerItemType; points: number }[]
  payCard: { legsPicked: number; legsWon: number; price: number }[]
}

/** GET /customers/{id}/teasers: the teasers one customer can place now. */
export interface CustomerTeasers {
  customerId: number
  /** True: only the customer's own list; false: the base offering. */
  hasOwnList: boolean
  listedTeaserIds: number[]
  offered: Teaser[]
}

/** A teaser's terms as accepted with a wager: the price by number of legs won. */
export interface TeaserTerms {
  teaserId: number | null
  name: string | null
  ties: TeaserTieRule
  payCard: { legs: number; price: number }[]
}

export interface SportType {
  id: number
  name: string
  code: string
}

export interface LineSet {
  id: number
  spread: number | null
  spreadJuice: number | null
  homeMoneyLine: number | null
  awayMoneyLine: number | null
  total: number | null
  overJuice: number | null
  underJuice: number | null
  offeringSpread: boolean
  offeringMoneyLine: boolean
  offeringTotal: boolean
  lastModified: string
}

export interface GamePeriod {
  id: number
  periodDescription: string
  periodNumber: number
  lines: LineSet | null
}

export interface Game {
  id: number
  sportTypeId: number
  sportName: string
  homeTeam: string
  awayTeam: string
  gameDate: string
  status: GameStatus
  rotationNumber: string | null
  periods: GamePeriod[]
}

export interface WagerItem {
  id: number
  gamePeriodId: number
  /** Position from 1; an if-bet plays its legs in this order. */
  legNumber: number
  homeTeam: string
  awayTeam: string
  periodDescription: string
  itemType: WagerItemType
  side: WagerSide
  /** Null only for a teaser leg on a market with no posted price (a teaser pays from its pay card). */
  lineAtTimeOfWager: number | null
  /** Home team's spread or the total when accepted; null for moneylines. Grading uses it. */
  pointsAtTimeOfWager: number | null
  /** If-bets: what the leg risks and wins; null for other types. */
  riskAmount: number | null
  winAmount: number | null
  status: WagerItemStatus
}

export type WagerItemStatus = 'Pending' | 'Won' | 'Lost' | 'Push' | 'NoAction'

/** A customer a wager can be taken for (ids are accounts-service ids). */
export interface CustomerSummary {
  id: number
  loginName: string
  agentId: number
  status: string
  canWager: boolean
}

/** Which of a customer's wagers to list: not graded yet, or graded (won, lost, push, no action). */
export type WagerListStatus = 'open' | 'settled'

export interface CustomerWagerQuery {
  status?: WagerListStatus
  /** Inclusive. */
  from?: Date
  /** Exclusive. */
  to?: Date
  page?: number
  pageSize?: number
}

export interface Wager {
  id: number
  customerId: number
  customerLoginName: string
  /** The login that placed the wager: the customer, its agent or a ticket writer. */
  placedBy: string | null
  wagerType: WagerType
  status: WagerStatus
  riskAmount: number
  winAmount: number
  actualPayout: number | null
  ticketNumber: string | null
  createdAt: string
  gradedAt: string | null
  teaser: TeaserTerms | null
  continueOnPush: boolean
  items: WagerItem[]
}

/** One leg as placing the wager now would accept it (the customer's agent shade included). */
export interface WagerQuoteItem {
  gamePeriodId: number
  itemType: WagerItemType
  side: WagerSide
  /** Null only for a teaser leg on a market with no posted price (a teaser pays from its pay card). */
  lineAtTimeOfWager: number | null
  /** For a teaser leg, the teased points it is graded at. */
  pointsAtTimeOfWager: number | null
  /** If-bets: what the leg risks and wins; null for other types. */
  riskAmount: number | null
  winAmount: number | null
}

/** POST /wagers/quote: the prices and to-win, without placing anything. */
export interface WagerQuote {
  customerId: number
  wagerType: WagerType
  riskAmount: number
  winAmount: number
  teaser: TeaserTerms | null
  continueOnPush: boolean
  items: WagerQuoteItem[]
}

export interface CreateWagerRequest {
  customerId: number
  wagerType: WagerType
  riskAmount: number
  idempotencyKey?: string
  /** Teasers only. */
  teaserId?: number
  /** If-bets only: a pushed leg still plays the next one. */
  continueOnPush?: boolean
  items: {
    gamePeriodId: number
    itemType: WagerItemType
    side: WagerSide
  }[]
}

// ── Admin / LinesManager types ────────────────────────────────────────────────

export interface SportTypeDetail {
  id: number
  name: string
  code: string
  isActive: boolean
  displayOrder: number
}

export interface CreateGameRequest {
  sportTypeId: number
  homeTeam: string
  awayTeam: string
  gameDate: string
  rotationNumber?: string
  periods: { periodDescription: string; periodNumber: number }[]
}

export interface UpdateGameRequest {
  homeTeam: string
  awayTeam: string
  gameDate: string
  rotationNumber?: string
}

export interface UpdateGameStatusRequest {
  status: GameStatus
}

export interface CreateGamePeriodRequest {
  periodDescription: string
  periodNumber: number
}

export interface CreateSportTypeRequest {
  name: string
  code: string
  displayOrder: number
}

export interface UpdateSportTypeRequest {
  name: string
  code: string
  isActive: boolean
  displayOrder: number
}

/** An agent's shade on a period: points on the spread and total (half points), cents on each moneyline. */
export interface LineShade {
  agentId: number
  spreadAdjustment: number | null
  homeMoneyLineAdjustment: number | null
  awayMoneyLineAdjustment: number | null
  totalAdjustment: number | null
}

export interface SetSpreadRequest {
  spread: number
  juice: number
}

export interface SetMoneyLineRequest {
  homeMoneyLine: number
  awayMoneyLine: number
}

export interface SetTotalRequest {
  total: number
  overJuice: number
  underJuice: number
}

export interface PagedResult<T> {
  items: T[]
  totalCount: number
  page: number
  pageSize: number
  totalPages: number
  hasPreviousPage: boolean
  hasNextPage: boolean
}

/** One period's final score, or noAction for a period that was not played. */
export interface PeriodScore {
  periodId: number
  homeScore?: number
  awayScore?: number
  noAction: boolean
}

export interface GradeGameRequest {
  periodScores: PeriodScore[]
}

export interface GradeGameResponse {
  gameId: number
  wagersGraded: number
  wagersWon: number
  wagersLost: number
  wagersPushed: number
  wagersNoAction: number
  totalPayout: number
  /** Settlements accounts-service did not accept (retried by betting-service). */
  ledgerSettlementFailures: number
}
