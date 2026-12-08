'use strict'

import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { useNavigate } from 'react-router-dom'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { bettingApi } from '@/api/bettingApi'
import { customerLookupError } from '@/lib/customerLookup'
import { formatDraftLeg } from '@/lib/formatWagerLeg'
import type { CustomerSummary, Teaser } from '@/types/betting'
import { useAuthStore } from '@/stores/authStore'
import { useWagerDraftStore } from '@/stores/wagerDraftStore'

/** The wager types that can be placed. */
const PLACEABLE_WAGER_TYPES = ['Straight', 'Parlay', 'Teaser', 'IfBet', 'Reverse', 'ActionReverse'] as const

const schema = z
  .object({
    // Staff and agents name the customer; a player (customer login) always wagers for itself.
    customer: z.string().trim().max(100, 'That is not a customer login').optional(),
    riskAmount: z.coerce
      .number()
      .positive('Amount must be positive')
      .max(100_000, 'Amount exceeds maximum'),
    wagerType: z.enum(PLACEABLE_WAGER_TYPES),
    teaserId: z.coerce.number().optional(),
    continueOnPush: z.boolean().optional(),
  })
  .refine((values) => values.wagerType !== 'Teaser' || (values.teaserId ?? 0) > 0, {
    message: 'Choose the teaser to place.',
    path: ['teaserId'],
  })

type FormValues = z.infer<typeof schema>

/** One cache entry per text typed, shared by the lookup shown and the one made on submit. */
function customerQuery(text: string): {
  queryKey: readonly [string, string]
  queryFn: () => Promise<CustomerSummary>
  retry: false
  staleTime: number
} {
  return { queryKey: ['customer', text] as const, queryFn: () => bettingApi.findCustomer(text), retry: false, staleTime: 30_000 }
}

/** A reverse of n plays is every ordered pair played as an if-bet: n·(n−1) bets. */
function reverseHelp(plays: number): string {
  const bets = plays * (plays - 1)
  return `Every pair of plays runs both ways as an if-bet: ${bets} ${bets === 1 ? 'bet' : 'bets'}, each risking the amount below.`
}

export function WagerEntryPage(): React.ReactElement {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  // A customer (player) login's own id: set only on a player login, which never picks a customer.
  const playerCustomerId = useAuthStore((state) => state.customerId)
  const playerLoginName = useAuthStore((state) => state.loginName)
  const isPlayer = playerCustomerId !== null
  const { items, setCustomer, setRiskAmount, setWagerType, setTeaserId, setContinueOnPush, removeItem } =
    useWagerDraftStore()

  const {
    register,
    handleSubmit,
    watch,
    setError,
    formState: { errors },
  } = useForm<FormValues>({
    resolver: zodResolver(schema),
    defaultValues: { wagerType: 'Straight', continueOnPush: false },
  })

  const wagerType = watch('wagerType')
  // The customer is opened when the field is left (legacy BetMaker "open customer").
  const [openedText, setOpenedText] = useState<string | null>(null)
  const opened = useQuery({ ...customerQuery(openedText ?? ''), enabled: openedText !== null })
  const teaserCustomerId = isPlayer ? playerCustomerId : (opened.data?.id ?? null)
  // Only the teasers offered to this customer (its own list, or the base offering). For a
  // player, GET /teasers already answers with the teasers offered to it.
  const teasers = useQuery({
    queryKey: isPlayer ? ['playerTeasers', playerCustomerId] : ['customerTeasers', teaserCustomerId],
    queryFn: async (): Promise<Teaser[]> =>
      isPlayer ? bettingApi.getTeasers() : (await bettingApi.getCustomerTeasers(teaserCustomerId ?? 0)).offered,
    enabled: wagerType === 'Teaser' && teaserCustomerId !== null,
  })
  const teaserPlaceholder =
    teaserCustomerId === null
      ? 'Enter the customer first'
      : teasers.isLoading
        ? 'Loading teasers…'
        : teasers.data?.length === 0
          ? isPlayer
            ? 'No teasers are offered to you'
            : 'No teasers are offered to this customer'
          : 'Pick a teaser'

  const onSubmit = async (values: FormValues): Promise<void> => {
    if (values.wagerType === 'Teaser' && items.some((i) => i.itemType !== 'Spread' && i.itemType !== 'Total')) {
      setError('wagerType', { message: 'Only spread and total plays can be teased.' })
      return
    }
    if (isPlayer) {
      // The server checks the player's own status and limits when the wager is quoted.
      setCustomer(playerCustomerId, playerLoginName)
    } else {
      const customerText = values.customer ?? ''
      if (customerText === '') {
        setError('customer', { message: 'Enter the customer login or ID' })
        return
      }
      let customer: CustomerSummary
      try {
        customer = await queryClient.fetchQuery(customerQuery(customerText))
      } catch (error) {
        setError('customer', { message: customerLookupError(error) })
        return
      }
      if (!customer.canWager) {
        setError('customer', { message: `${customer.loginName} cannot wager (${customer.status}).` })
        return
      }
      setCustomer(customer.id, customer.loginName)
    }
    setRiskAmount(String(values.riskAmount))
    setWagerType(values.wagerType)
    setTeaserId(values.wagerType === 'Teaser' ? (values.teaserId ?? null) : null)
    // An action reverse always continues; the server records it so.
    setContinueOnPush((values.wagerType === 'IfBet' || values.wagerType === 'Reverse') && values.continueOnPush === true)
    navigate('/wager/confirm')
  }

  if (items.length === 0) {
    return (
      <div className="p-8 text-center text-gray-500">
        No games selected.{' '}
        <a href="/sports" className="text-blue-600 underline">
          Pick a game
        </a>
      </div>
    )
  }

  return (
    <div className="p-6 max-w-lg mx-auto">
      <h1 className="text-2xl font-bold text-gray-900 mb-6">{isPlayer ? 'Place Bet' : 'Create Wager'}</h1>

      <div className="mb-6 space-y-2">
        <h2 className="text-sm font-semibold uppercase text-gray-500">Selected Plays</h2>
        {items.map((item) => (
          <div key={item.gamePeriodId} className="flex items-center justify-between rounded border border-gray-200 bg-white px-4 py-2 text-sm">
            <div>
              <span className="font-medium">{formatDraftLeg(item)}</span>
              <span className="ml-2 text-gray-500">{item.itemType === 'MoneyLine' ? 'Moneyline' : item.itemType}</span>
              <div className="text-xs text-gray-400">{item.awayTeam} @ {item.homeTeam} · {item.periodDescription}</div>
            </div>
            <button
              type="button"
              onClick={() => removeItem(item.gamePeriodId)}
              className="ml-4 text-red-500 hover:text-red-700 text-xs"
            >
              Remove
            </button>
          </div>
        ))}
      </div>

      <form onSubmit={handleSubmit(onSubmit)} className="space-y-4">
        {!isPlayer && (
          <div>
            <label htmlFor="customer" className="block text-sm font-medium text-gray-700">Customer (login or ID)</label>
            <input
              id="customer"
              type="text"
              autoComplete="off"
              {...register('customer', {
                onBlur: (event: React.FocusEvent<HTMLInputElement>) => {
                  const text = event.target.value.trim()
                  setOpenedText(text === '' ? null : text)
                },
              })}
              className="mt-1 block w-full rounded-md border-gray-300 shadow-sm focus:border-blue-500 focus:ring-blue-500 sm:text-sm"
            />
            {errors.customer ? (
              <p className="mt-1 text-xs text-red-600">{errors.customer.message}</p>
            ) : opened.isError ? (
              <p className="mt-1 text-xs text-red-600">{customerLookupError(opened.error)}</p>
            ) : opened.data ? (
              <p className="mt-1 text-xs text-gray-600" data-testid="opened-customer">
                {opened.data.loginName} (#{opened.data.id}) · {opened.data.canWager ? opened.data.status : `cannot wager (${opened.data.status})`}
              </p>
            ) : null}
          </div>
        )}

        <div>
          <label htmlFor="wagerType" className="block text-sm font-medium text-gray-700">Wager Type</label>
          <select
            id="wagerType"
            {...register('wagerType')}
            className="mt-1 block w-full rounded-md border-gray-300 shadow-sm focus:border-blue-500 focus:ring-blue-500 sm:text-sm"
          >
            <option value="Straight">Straight</option>
            <option value="Parlay">Parlay</option>
            <option value="Teaser">Teaser</option>
            <option value="IfBet">If Bet</option>
            <option value="Reverse">Reverse</option>
            <option value="ActionReverse">Action Reverse</option>
          </select>
          {errors.wagerType && <p className="mt-1 text-xs text-red-600">{errors.wagerType.message}</p>}
        </div>

        {wagerType === 'Teaser' && (
          <div>
            <label htmlFor="teaserId" className="block text-sm font-medium text-gray-700">Teaser</label>
            <select
              id="teaserId"
              {...register('teaserId')}
              className="mt-1 block w-full rounded-md border-gray-300 shadow-sm focus:border-blue-500 focus:ring-blue-500 sm:text-sm"
            >
              <option value="">{teaserPlaceholder}</option>
              {teasers.data?.map((teaser) => (
                <option key={teaser.id} value={teaser.id}>
                  {teaser.name} ({teaser.minPicks === teaser.maxPicks ? teaser.minPicks : `${teaser.minPicks}–${teaser.maxPicks}`} teams)
                </option>
              ))}
            </select>
            {errors.teaserId && <p className="mt-1 text-xs text-red-600">{errors.teaserId.message}</p>}
            {teasers.isError && <p className="mt-1 text-xs text-red-600">The teasers could not be loaded.</p>}
          </div>
        )}

        {(wagerType === 'IfBet' || wagerType === 'Reverse') && (
          <div className="space-y-1">
            <label className="flex items-center gap-2 text-sm text-gray-700">
              <input type="checkbox" {...register('continueOnPush')} className="rounded border-gray-300" />
              Continue on push
            </label>
            <p className="text-xs text-gray-500">
              {wagerType === 'IfBet'
                ? 'The plays run in the order listed; each risks the amount below. A loss ends the chain.'
                : reverseHelp(items.length)}
            </p>
          </div>
        )}

        {wagerType === 'ActionReverse' && (
          <p className="text-xs text-gray-500">
            {reverseHelp(items.length)} A push or no action always goes on to the other play.
          </p>
        )}

        <div>
          <label htmlFor="riskAmount" className="block text-sm font-medium text-gray-700">Risk Amount ($)</label>
          <input
            id="riskAmount"
            type="number"
            step="0.01"
            {...register('riskAmount')}
            className="mt-1 block w-full rounded-md border-gray-300 shadow-sm focus:border-blue-500 focus:ring-blue-500 sm:text-sm"
          />
          {errors.riskAmount && <p className="mt-1 text-xs text-red-600">{errors.riskAmount.message}</p>}
        </div>

        <button
          type="submit"
          className="w-full rounded-md bg-blue-600 px-4 py-2 text-sm font-semibold text-white shadow-sm hover:bg-blue-700 focus:outline-none focus:ring-2 focus:ring-blue-500"
        >
          Review Wager
        </button>
      </form>
    </div>
  )
}
