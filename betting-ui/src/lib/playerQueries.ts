'use strict'

import { useQuery, type UseQueryResult } from '@tanstack/react-query'
import { addDays, addWeeks, startOfWeek } from 'date-fns'
import { accountsApi } from '@/api/accountsApi'
import { bettingApi } from '@/api/bettingApi'
import type { PlayerAccount, WagerLimits } from '@/types/account'
import type { PagedResult, Wager } from '@/types/betting'

/** As many bets as one list asks for (the service's page limit). */
export const LIST_SIZE = 200
/** The account's figures are re-read this often (a graded game moves the balance). */
const ACCOUNT_REFRESH_MS = 60_000

/** The query keys a placed bet makes stale: the account's figures and the player's bets. */
export const PLAYER_ACCOUNT_KEY = 'playerAccount'
export const MY_BETS_KEY = 'myBets'

/** The Monday a week starts on, in the player's own time: 0 is this week, -1 the one before. */
export function weekStart(offset = 0): Date {
  return addWeeks(startOfWeek(new Date(), { weekStartsOn: 1 }), offset)
}

/** The player's account in accounts-service: balance, pending, available and limits. */
export function usePlayerAccount(customerId: number | null): UseQueryResult<PlayerAccount> {
  return useQuery({
    queryKey: [PLAYER_ACCOUNT_KEY, customerId],
    queryFn: () => accountsApi.getAccount(customerId ?? 0),
    enabled: customerId !== null,
    refetchInterval: ACCOUNT_REFRESH_MS,
  })
}

/** Limits change only when an agent edits them: read once in a while, not on every page. */
const LIMITS_STALE_MS = 5 * 60_000

/** The player's betting limits (max straight, parlay, teaser, if-bet wager; parlay legs). */
export function usePlayerWagerLimits(customerId: number | null): UseQueryResult<WagerLimits> {
  return useQuery({
    queryKey: ['playerWagerLimits', customerId],
    queryFn: () => accountsApi.getWagerLimits(customerId ?? 0),
    enabled: customerId !== null,
    staleTime: LIMITS_STALE_MS,
  })
}

/** The player's bets settled (graded) in the week starting on `start`. */
export function useSettledWeek(customerId: number, start: Date): UseQueryResult<PagedResult<Wager>> {
  return useQuery({
    queryKey: [MY_BETS_KEY, customerId, 'settled', start.toISOString()],
    queryFn: () => bettingApi.getWagersByCustomer(customerId, { status: 'settled', from: start, to: addDays(start, 7), pageSize: LIST_SIZE }),
  })
}
