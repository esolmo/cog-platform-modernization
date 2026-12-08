'use strict'

export interface CasinoPlayer {
  customerId: string
  nickname: string
  externalPlayerId: string
  registeredAt: string
}

export interface CasinoSession {
  customerId: string
  nickname: string
  lobbyUrl: string
  casinoBalance: number
  bonusBalance: number
  playthrough: number
}

export interface CasinoBalance {
  availableBalance: number
  casinoBalance: number
  bonusBalance: number
}

export interface TransferResult {
  success: boolean
  availableBalance: number
  casinoBalance: number
  errorMessage?: string
}

export interface ApiError {
  error: string
  code: string
}

/**
 * How a deposit or withdrawal ended. casino-service answers 202 with { error, code } when the
 * transfer is in flight and support will finish it (TRANSFER_PENDING, SETTLEMENT_PENDING): it is
 * neither done nor refused, and must not be retried.
 */
export type TransferOutcome =
  | { status: 'completed'; result: TransferResult }
  | { status: 'pending'; message: string }
