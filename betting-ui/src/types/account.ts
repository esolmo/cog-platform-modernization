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
