'use strict'

/** The money side of a customer's account, as accounts-service keeps it. */
export interface AccountBalance {
  creditLimit: number
  /** The most one wager may risk. */
  wagerLimit: number
  currentBalance: number
  /** What the open (pending) wagers risk. */
  pendingWagerBalance: number
  pendingWagerCount: number
  /** What the customer may still risk: credit and balance, less the pending wagers. */
  availableCredit: number
  freePlayBalance: number
}

/** A customer's account (accounts-service GET /api/customers/{id}), the fields a player sees. */
export interface PlayerAccount {
  id: number
  loginName: string
  status: string
  balance: AccountBalance
}

/**
 * A customer's betting limits (accounts-service GET /api/customers/{id}/wager-limits). A maximum
 * of 0 means no limit; betting-service enforces them when a wager is quoted and placed.
 */
export interface WagerLimits {
  customerId: number
  /** The most one straight bet may risk: spread, total or moneyline alike. */
  maxStraightWager: number
  maxParlayWager: number
  /** A parlay's to-win is cut down to this (the bet is still taken). */
  maxParlayPayout: number
  maxTeaserWager: number
  /** Also the maximum for reverses, which are if-bets. */
  maxIfBetWager: number
  maxParlayLegs: number
  minimumWager: number
}

/** A transaction kind, as accounts-service names it. */
export type TransactionType =
  | 'Wire'
  | 'Cash'
  | 'Check'
  | 'BankTransfer'
  | 'FreePlay'
  | 'CreditAdjustment'
  | 'WagerSettlement'
  | 'Reversal'
  | 'CasinoAdjustment'
  | 'ManualCorrection'

/** A posting to the customer's balance (accounts-service GET /api/transactions/by-customer/{id}). */
export interface AccountTransaction {
  id: number
  customerId: number
  /** Credit raises the balance, Debit lowers it. */
  code: 'Credit' | 'Debit'
  type: TransactionType
  amount: number
  balanceBefore: number
  balanceAfter: number
  description: string | null
  reference: string | null
  transactionDate: string
}

export interface TransactionQuery {
  /** Inclusive. */
  from?: Date
  /** Exclusive. */
  to?: Date
  /** Leave out the wager settlements: deposits, withdrawals and adjustments only. */
  excludeWagers?: boolean
  page?: number
  pageSize?: number
}
