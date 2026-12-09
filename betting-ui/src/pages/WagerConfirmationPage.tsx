'use strict'

import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from 'react-router-dom'
import { v4 as uuidv4 } from 'uuid'
import { bettingApi } from '@/api/bettingApi'
import { StraightBetsConfirmation } from '@/components/StraightBetsConfirmation'
import { formatQuotedLeg } from '@/lib/formatWagerLeg'
import { useAuthStore } from '@/stores/authStore'
import { MY_BETS_KEY, PLAYER_ACCOUNT_KEY } from '@/lib/playerQueries'
import { useWagerDraftStore } from '@/stores/wagerDraftStore'
import { useEffect, useRef, useState } from 'react'
import type { CreateWagerRequest } from '@/types/betting'

/**
 * The wager on the slip, quoted, to place. Several straights (the slip leaves the single amount
 * empty and gives each pick its own) are confirmed as one bet each.
 */
export function WagerConfirmationPage(): React.ReactElement {
  // Chosen when the page opens: placing clears the draft, which must not swap the page under it.
  const [isStraightBets] = useState(() => {
    const draft = useWagerDraftStore.getState()
    return draft.wagerType === 'Straight' && draft.riskAmount === '' && draft.items.length > 0
  })
  return isStraightBets ? <StraightBetsConfirmation /> : <SingleWagerConfirmation />
}

function SingleWagerConfirmation(): React.ReactElement {
  const navigate = useNavigate()
  const isPlayer = useAuthStore((s) => s.customerId !== null)
  const queryClient = useQueryClient()
  const { customerId, customerLoginName, wagerType, riskAmount, teaserId, continueOnPush, items, clearDraft } = useWagerDraftStore()
  const idempotencyKey = useRef(uuidv4())
  // A plain ref (not React state) so it's immediately visible on the very next render,
  // even one triggered synchronously by clearDraft() before this component's own
  // mutation.isSuccess re-render has flushed — otherwise the empty-draft redirect below
  // can race ahead of the success navigation and send the user back to /sports.
  const submittedRef = useRef(false)

  const request: CreateWagerRequest = {
    customerId: customerId ?? 0,
    wagerType,
    riskAmount: parseFloat(riskAmount),
    ...(wagerType === 'Teaser' && teaserId !== null ? { teaserId } : {}),
    ...(wagerType === 'IfBet' || wagerType === 'Reverse' ? { continueOnPush } : {}),
    items: items.map((i) => ({
      gamePeriodId: i.gamePeriodId,
      itemType: i.itemType,
      side: i.side,
    })),
  }

  // The customer is priced at its agent's lines (shades), which can differ from the posted
  // prices the legs were picked at: show what placing will actually accept.
  const quote = useQuery({
    queryKey: ['wagerQuote', request],
    queryFn: () => bettingApi.quoteWager(request),
    enabled: customerId !== null && items.length > 0 && !submittedRef.current,
    retry: false,
  })

  const mutation = useMutation({
    mutationFn: () => bettingApi.createWager({ ...request, idempotencyKey: idempotencyKey.current }),
    onSuccess: (wager) => {
      submittedRef.current = true
      // The bet moves the balance and joins the open bets.
      void queryClient.invalidateQueries({ queryKey: [PLAYER_ACCOUNT_KEY] })
      void queryClient.invalidateQueries({ queryKey: [MY_BETS_KEY] })
      // A player goes back to the board, which says the bet was placed; staff and agents to the
      // pending wagers.
      if (isPlayer) navigate('/sports', { state: { placedWagerId: wager.id } })
      else navigate(`/wagers/pending`, { state: { newWagerId: wager.id } })
      clearDraft()
    },
  })

  const isEmpty = (!customerId || items.length === 0) && !submittedRef.current
  const isReverse = wagerType === 'Reverse' || wagerType === 'ActionReverse'

  useEffect(() => {
    if (isEmpty) navigate('/sports')
  }, [isEmpty, navigate])

  if (isEmpty) {
    return <></>
  }

  return (
    <div className="p-6 max-w-lg mx-auto">
      <h1 className="text-2xl font-bold text-gray-900 mb-6">{isPlayer ? 'Confirm Bet' : 'Confirm Wager'}</h1>

      <div className="rounded-lg border border-gray-200 bg-white p-4 mb-6 space-y-3">
        <div className="flex justify-between text-sm">
          <span className="text-gray-500">{isPlayer ? 'Account' : 'Customer'}</span>
          <span className="font-medium" data-testid="customer">
            {customerLoginName ? `${customerLoginName} (#${customerId})` : customerId}
          </span>
        </div>
        <div className="flex justify-between text-sm">
          <span className="text-gray-500">Wager Type</span>
          <span className="font-medium">{wagerType}</span>
        </div>
        {wagerType === 'Teaser' && (
          <div className="flex justify-between text-sm">
            <span className="text-gray-500">Teaser</span>
            <span className="font-medium" data-testid="teaser-name">{quote.data?.teaser?.name ?? '…'}</span>
          </div>
        )}
        {(wagerType === 'IfBet' || isReverse) && (
          <div className="flex justify-between text-sm">
            <span className="text-gray-500">Continue on push</span>
            <span className="font-medium">{continueOnPush || wagerType === 'ActionReverse' ? 'Yes' : 'No'}</span>
          </div>
        )}
        <div className="flex justify-between text-sm">
          <span className="text-gray-500">
            {wagerType === 'IfBet' ? 'Risk Amount (each play)' : isReverse ? 'Risk Amount (each if-bet)' : 'Risk Amount'}
          </span>
          <span className="font-medium">${parseFloat(riskAmount).toFixed(2)}</span>
        </div>
        {isReverse && (
          <div className="flex justify-between text-sm">
            <span className="text-gray-500">Total Risk ({items.length * (items.length - 1)} if-bets)</span>
            <span className="font-medium" data-testid="total-risk">
              {quote.data ? `$${quote.data.riskAmount.toFixed(2)}` : '…'}
            </span>
          </div>
        )}
        <div className="flex justify-between text-sm">
          <span className="text-gray-500">To Win</span>
          <span className="font-medium text-green-700" data-testid="quoted-win">
            {quote.data ? `$${quote.data.winAmount.toFixed(2)}` : '…'}
          </span>
        </div>
        <hr />
        {items.map((item, index) => {
          const quoted = quote.data?.items.find((q) => q.gamePeriodId === item.gamePeriodId)
          return (
            <div key={item.gamePeriodId} className="text-sm">
              <div className="font-medium">
                {wagerType === 'IfBet' && <span className="mr-1 text-gray-500">{index + 1}.</span>}
                {formatQuotedLeg(item, quoted)}
                {quoted?.winAmount != null && (
                  <span className="ml-2 text-green-700" data-testid="leg-win">
                    to win ${quoted.winAmount.toFixed(2)}
                  </span>
                )}
              </div>
              <div className="text-xs text-gray-400">{item.awayTeam} @ {item.homeTeam} · {item.periodDescription}</div>
            </div>
          )
        })}
        <p className="text-xs text-gray-400">
          {isPlayer
            ? wagerType === 'Teaser'
              ? "Points are teased; the price is the teaser's pay card. These are your prices: placing the bet checks them again."
              : 'These are your prices: placing the bet checks them again.'
            : wagerType === 'Teaser'
              ? "Points are teased; the price is the teaser's pay card. Lines include the customer's agent adjustments."
              : "Prices include the customer's agent line adjustments."}
        </p>
      </div>

      {quote.isError && (
        <div className="mb-4 rounded-md bg-red-50 p-3 text-sm text-red-700">
          This wager cannot be priced right now. Go back and check the selection.
        </div>
      )}

      {mutation.isError && (
        <div className="mb-4 rounded-md bg-red-50 p-3 text-sm text-red-700">
          Failed to submit wager. Please try again.
        </div>
      )}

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
          disabled={mutation.isPending || !quote.isSuccess}
          className="flex-1 rounded-md bg-green-600 px-4 py-2 text-sm font-semibold text-white hover:bg-green-700 disabled:opacity-50"
        >
          {mutation.isPending ? 'Submitting...' : isPlayer ? 'Place Bet' : 'Submit Wager'}
        </button>
      </div>
    </div>
  )
}
