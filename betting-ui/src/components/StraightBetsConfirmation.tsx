'use strict'

import { useEffect, useRef, useState } from 'react'
import { useMutation, useQueries, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from 'react-router-dom'
import { v4 as uuidv4 } from 'uuid'
import { bettingApi } from '@/api/bettingApi'
import { apiErrorMessage } from '@/lib/apiError'
import { formatDraftLeg, formatQuotedLeg } from '@/lib/formatWagerLeg'
import { money } from '@/lib/money'
import { MY_BETS_KEY, PLAYER_ACCOUNT_KEY } from '@/lib/playerQueries'
import { useAuthStore } from '@/stores/authStore'
import { useWagerDraftStore, type WagerDraftItem } from '@/stores/wagerDraftStore'
import type { CreateWagerRequest } from '@/types/betting'

/** "Bet"/"Bets" for a player, "Wager"/"Wagers" for staff, as the page's heading says. */
function placeNoun(isPlayer: boolean, count: number): string {
  const noun = isPlayer ? 'Bet' : 'Wager'
  return count === 1 ? noun : `${noun}s`
}

/** Some straights were placed before one was refused: those placed leave the slip. */
class PlacementStopped extends Error {
  constructor(
    readonly placedIds: number[],
    /** The game periods of the bets placed, which leave the slip. */
    readonly placedPeriodIds: number[],
    readonly refused: WagerDraftItem,
    readonly reason: string,
  ) {
    super(reason)
  }
}

/**
 * Several straight bets confirmed together (legacy "Your Current Wagers"): each pick is its own
 * wager with its own amount, priced at the customer's lines. Placing sends them one by one, each
 * with its own idempotency key, so a retry never places one twice. If one is refused, the ones
 * already placed leave the slip and the rest stay to be fixed or placed again.
 */
export function StraightBetsConfirmation(): React.ReactElement {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const isPlayer = useAuthStore((s) => s.customerId !== null)
  const { customerId, customerLoginName, items, stakes, removeItem, clearDraft } = useWagerDraftStore()
  // One key per pick for the life of this page: a second press re-sends the same keys.
  const idempotencyKeys = useRef(new Map<number, string>())
  const keyFor = (gamePeriodId: number): string => {
    const known = idempotencyKeys.current.get(gamePeriodId)
    if (known !== undefined) return known
    const key = uuidv4()
    idempotencyKeys.current.set(gamePeriodId, key)
    return key
  }
  // Bets placed by an earlier press that stopped part way.
  const [placedEarlier, setPlacedEarlier] = useState<number[]>([])
  const [stopped, setStopped] = useState<string | null>(null)
  // Set before the draft is cleared, so the empty-slip check below does not race the navigation.
  const submittedRef = useRef(false)
  const isEmpty = (customerId === null || items.length === 0) && !submittedRef.current
  useEffect(() => {
    if (isEmpty) navigate('/sports')
  }, [isEmpty, navigate])

  const requestFor = (item: WagerDraftItem): CreateWagerRequest => ({
    customerId: customerId ?? 0,
    wagerType: 'Straight',
    riskAmount: Number(stakes[item.gamePeriodId]),
    items: [{ gamePeriodId: item.gamePeriodId, itemType: item.itemType, side: item.side }],
  })

  const quotes = useQueries({
    queries: items.map((item) => {
      const request = requestFor(item)
      return {
        queryKey: ['wagerQuote', request],
        queryFn: () => bettingApi.quoteWager(request),
        retry: false,
        enabled: customerId !== null && !submittedRef.current,
      }
    }),
  })
  const allQuoted = quotes.length > 0 && quotes.every((quote) => quote.isSuccess)
  const totalRisk = items.reduce((sum, item) => sum + Number(stakes[item.gamePeriodId]), 0)
  const totalWin = quotes.reduce((sum, quote) => sum + (quote.data?.winAmount ?? 0), 0)

  const mutation = useMutation({
    mutationFn: async (): Promise<number[]> => {
      const placedIds: number[] = []
      const placedPeriodIds: number[] = []
      for (const item of items) {
        try {
          const wager = await bettingApi.createWager({ ...requestFor(item), idempotencyKey: keyFor(item.gamePeriodId) })
          placedIds.push(wager.id)
          placedPeriodIds.push(item.gamePeriodId)
        } catch (error) {
          throw new PlacementStopped(placedIds, placedPeriodIds, item, apiErrorMessage(error, 'It could not be placed.'))
        }
      }
      return placedIds
    },
    onMutate: () => setStopped(null),
    onSuccess: (placedIds) => {
      submittedRef.current = true
      void queryClient.invalidateQueries({ queryKey: [PLAYER_ACCOUNT_KEY] })
      void queryClient.invalidateQueries({ queryKey: [MY_BETS_KEY] })
      const allIds = [...placedEarlier, ...placedIds]
      if (isPlayer) navigate('/sports', { state: { placedWagerIds: allIds } })
      else navigate('/wagers/pending', { state: { newWagerId: allIds[allIds.length - 1] } })
      clearDraft()
    },
    onError: (error) => {
      if (!(error instanceof PlacementStopped)) {
        setStopped('The bets could not be placed. Please try again.')
        return
      }
      if (error.placedIds.length > 0) {
        void queryClient.invalidateQueries({ queryKey: [PLAYER_ACCOUNT_KEY] })
        void queryClient.invalidateQueries({ queryKey: [MY_BETS_KEY] })
      }
      // The placed ones come off the slip, so going back cannot place them again.
      error.placedPeriodIds.forEach((gamePeriodId) => removeItem(gamePeriodId))
      setPlacedEarlier((earlier) => [...earlier, ...error.placedIds])
      setStopped(`${formatDraftLeg(error.refused)} was not placed: ${error.reason}`)
    },
  })

  const placedSoFar = placedEarlier.length
  if (isEmpty) return <></>

  return (
    <div className="mx-auto max-w-lg p-6">
      <h1 className="mb-6 text-2xl font-bold text-gray-900">{isPlayer ? `Confirm ${items.length} Bets` : `Confirm ${items.length} Wagers`}</h1>

      <div className="mb-6 space-y-3 rounded-lg border border-gray-200 bg-white p-4">
        <div className="flex justify-between text-sm">
          <span className="text-gray-500">{isPlayer ? 'Account' : 'Customer'}</span>
          <span className="font-medium" data-testid="customer">
            {customerLoginName ? `${customerLoginName} (#${customerId})` : customerId}
          </span>
        </div>
        <div className="flex justify-between text-sm">
          <span className="text-gray-500">Wager Type</span>
          <span className="font-medium">Straight, one bet per pick</span>
        </div>
        <hr />
        <table className="w-full text-sm">
          <thead>
            <tr className="text-xs text-gray-500">
              <th scope="col" className="pb-1 text-left font-medium">Bet</th>
              <th scope="col" className="pb-1 text-right font-medium">Risk</th>
              <th scope="col" className="pb-1 text-right font-medium">To Win</th>
            </tr>
          </thead>
          <tbody>
            {items.map((item, index) => {
              const quote = quotes[index]
              const quoted = quote?.data?.items.find((q) => q.gamePeriodId === item.gamePeriodId)
              return (
                <tr key={item.gamePeriodId} data-testid="straight-bet" className="align-top">
                  <td className="py-1">
                    <div className="font-medium">{formatQuotedLeg(item, quoted)}</div>
                    <div className="text-xs text-gray-400">{item.awayTeam} @ {item.homeTeam} · {item.periodDescription}</div>
                    {quote?.isError && (
                      <div className="text-xs text-red-600">{apiErrorMessage(quote.error, 'This bet cannot be priced.')}</div>
                    )}
                  </td>
                  <td className="py-1 text-right">{money(Number(stakes[item.gamePeriodId]))}</td>
                  <td className="py-1 text-right text-green-700">{quote?.data ? money(quote.data.winAmount) : '…'}</td>
                </tr>
              )
            })}
          </tbody>
          <tfoot>
            <tr className="border-t border-gray-200 font-semibold">
              <td className="pt-2">Total</td>
              <td className="pt-2 text-right" data-testid="total-risk">{money(totalRisk)}</td>
              <td className="pt-2 text-right text-green-700" data-testid="total-win">{allQuoted ? money(totalWin) : '…'}</td>
            </tr>
          </tfoot>
        </table>
        <p className="text-xs text-gray-400">
          {isPlayer
            ? 'These are your prices: placing the bets checks them again. Each bet stands on its own.'
            : "Prices include the customer's agent line adjustments. Each bet stands on its own."}
        </p>
      </div>

      {placedSoFar > 0 && (
        <div role="status" className="mb-4 rounded-md bg-emerald-50 p-3 text-sm text-emerald-800">
          Placed {placedSoFar === 1 ? 'bet' : 'bets'} {placedEarlier.map((id) => `#${id}`).join(', ')}.
        </div>
      )}
      {stopped !== null && <div role="alert" className="mb-4 rounded-md bg-red-50 p-3 text-sm text-red-700">{stopped}</div>}

      <div className="flex gap-3">
        <button
          type="button"
          onClick={() => navigate(-1)}
          disabled={mutation.isPending}
          className="flex-1 rounded-md border border-gray-300 bg-white px-4 py-2 text-sm font-medium text-gray-700 hover:bg-gray-50"
        >
          Back
        </button>
        <button
          type="button"
          onClick={() => mutation.mutate()}
          disabled={mutation.isPending || !allQuoted}
          className="flex-1 rounded-md bg-green-600 px-4 py-2 text-sm font-semibold text-white hover:bg-green-700 disabled:opacity-50"
        >
          {mutation.isPending ? 'Placing...' : `Place ${items.length} ${placeNoun(isPlayer, items.length)}`}
        </button>
      </div>
    </div>
  )
}
