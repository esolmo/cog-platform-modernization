'use strict'

import { useEffect, useState } from 'react'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { useNavigate } from 'react-router-dom'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { bettingApi } from '@/api/bettingApi'
import { customerLookupError } from '@/lib/customerLookup'
import { formatDraftLeg } from '@/lib/formatWagerLeg'
import { money } from '@/lib/money'
import { PLACEABLE_WAGER_TYPES, WAGER_TYPE_LABELS } from '@/lib/wagerTypes'
import type { CustomerSummary, Teaser } from '@/types/betting'
import { useAuthStore } from '@/stores/authStore'
import { useWagerDraftStore } from '@/stores/wagerDraftStore'

/** The most one wager may risk, whatever the customer's own limits (the server checks those). */
const MAX_RISK = 100_000

const schema = z
  .object({
    // Staff and agents name the customer; a player (customer login) always wagers for itself.
    customer: z.string().trim().max(100, 'That is not a customer login').optional(),
    // Straights take an amount per pick instead (the draft's stakes).
    riskAmount: z.preprocess(
      (value) => (value === '' || value === undefined || Number.isNaN(value) ? undefined : value),
      z.coerce.number().positive('Amount must be positive').max(MAX_RISK, 'Amount exceeds maximum').optional(),
    ),
    wagerType: z.enum(PLACEABLE_WAGER_TYPES),
    teaserId: z.coerce.number().optional(),
    continueOnPush: z.boolean().optional(),
  })
  .refine((values) => values.wagerType === 'Straight' || values.riskAmount !== undefined, {
    message: 'Amount must be positive',
    path: ['riskAmount'],
  })
  .refine((values) => values.wagerType !== 'Teaser' || (values.teaserId ?? 0) > 0, {
    message: 'Choose the teaser to place.',
    path: ['teaserId'],
  })

type FormValues = z.infer<typeof schema>

/** Why a straight's amount cannot be bet, or null when it can. */
function stakeError(text: string | undefined): string | null {
  const amount = Number(text ?? '')
  if (text === undefined || text.trim() === '' || !(amount > 0)) return 'Enter an amount'
  return amount > MAX_RISK ? 'Amount exceeds maximum' : null
}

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

interface WagerSlipProps {
  /** A full page (staff wager entry) or the player's bet slip panel beside the board. */
  variant?: 'page' | 'panel'
}

/**
 * The plays on the slip and how to bet them: wager type, teaser, continue-on-push, amount, and
 * (for staff and agents) the customer. Going on records them in the draft and opens the
 * confirmation, which quotes the wager. Shown only when the slip has plays.
 */
export function WagerSlip({ variant = 'page' }: WagerSlipProps): React.ReactElement {
  const isPanel = variant === 'panel'
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  // A customer (player) login's own id: set only on a player login, which never picks a customer.
  const playerCustomerId = useAuthStore((state) => state.customerId)
  const playerLoginName = useAuthStore((state) => state.loginName)
  const isPlayer = playerCustomerId !== null
  const { items, stakes, setStake, wagerType: draftWagerType, setCustomer, setRiskAmount, setWagerType, setTeaserId, setContinueOnPush, removeItem } =
    useWagerDraftStore()
  // Coming back from the confirmation keeps what was chosen.
  const draft = useWagerDraftStore.getState()

  const {
    register,
    handleSubmit,
    watch,
    setValue,
    setError,
    formState: { errors },
  } = useForm<FormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      wagerType: draft.wagerType,
      continueOnPush: draft.continueOnPush,
      ...(draft.riskAmount === '' ? {} : { riskAmount: Number(draft.riskAmount) }),
      ...(draft.teaserId === null ? {} : { teaserId: draft.teaserId }),
    },
  })

  // On the player's slip the bet type is picked above it (BetTypePicker), into the draft.
  useEffect(() => {
    if (isPanel) setValue('wagerType', draftWagerType, { shouldValidate: false })
  }, [isPanel, draftWagerType, setValue])
  const wagerType = watch('wagerType')
  const isStraight = wagerType === 'Straight'
  // Straights: the picks whose amount is missing or too much, by game period.
  const [stakeErrors, setStakeErrors] = useState<Record<number, string>>({})
  const totalStake = items.reduce((sum, item) => sum + (stakeError(stakes[item.gamePeriodId]) === null ? Number(stakes[item.gamePeriodId]) : 0), 0)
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
    if (values.wagerType === 'Straight') {
      const missing = Object.fromEntries(
        items.flatMap((item) => {
          const error = stakeError(stakes[item.gamePeriodId])
          return error === null ? [] : [[item.gamePeriodId, error] as const]
        }),
      )
      setStakeErrors(missing)
      if (Object.keys(missing).length > 0) return
    }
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
    // One straight is confirmed as before; several go to the confirmation as one bet each.
    const onlyPick = items.length === 1 ? items[0] : undefined
    setRiskAmount(
      values.wagerType !== 'Straight'
        ? String(values.riskAmount)
        : onlyPick === undefined ? '' : String(Number(stakes[onlyPick.gamePeriodId])),
    )
    setWagerType(values.wagerType)
    setTeaserId(values.wagerType === 'Teaser' ? (values.teaserId ?? null) : null)
    // An action reverse always continues; the server records it so.
    setContinueOnPush((values.wagerType === 'IfBet' || values.wagerType === 'Reverse') && values.continueOnPush === true)
    navigate('/wager/confirm')
  }

  return (
    <div>
      <div className={isPanel ? 'mb-4 space-y-2' : 'mb-6 space-y-2'}>
        {!isPanel && <h2 className="text-sm font-semibold uppercase text-gray-500">Selected Plays</h2>}
        {items.map((item) => (
          <div key={item.gamePeriodId} className="rounded border border-gray-200 bg-white px-4 py-2 text-sm">
          <div className="flex items-center justify-between">
            <div>
              <span className="font-medium">{formatDraftLeg(item)}</span>
              <span className="ml-2 text-gray-500">{item.itemType === 'MoneyLine' ? 'Moneyline' : item.itemType}</span>
              <div className="text-xs text-gray-400">{item.awayTeam} @ {item.homeTeam} · {item.periodDescription}</div>
            </div>
            <button
              type="button"
              onClick={() => removeItem(item.gamePeriodId)}
              aria-label={`Remove ${formatDraftLeg(item)}`}
              className="ml-4 text-red-500 hover:text-red-700 text-xs"
            >
              Remove
            </button>
          </div>
          {isStraight && (
            <div className="mt-2">
              <div className="flex items-center gap-2">
                <span aria-hidden="true" className="text-xs text-gray-600">Risk ($)</span>
                <input
                  type="number"
                  step="0.01"
                  min="0"
                  inputMode="decimal"
                  aria-label={`Risk on ${formatDraftLeg(item)}`}
                  value={stakes[item.gamePeriodId] ?? ''}
                  onChange={(event) => setStake(item.gamePeriodId, event.target.value)}
                  className="block w-28 rounded-md border border-gray-300 bg-white px-2 py-1 text-sm shadow-sm focus:border-indigo-500 focus:outline-none focus:ring-1 focus:ring-indigo-500"
                />
              </div>
              {stakeErrors[item.gamePeriodId] && (
                <p className="mt-1 text-xs text-red-600">{stakeErrors[item.gamePeriodId]}</p>
              )}
            </div>
          )}
          </div>
        ))}
        {isStraight && items.length > 1 && (
          <p className="flex justify-between text-xs text-gray-600" data-testid="straight-total">
            <span>{items.length} bets, one per pick</span>
            <span>Total risk {money(totalStake)}</span>
          </p>
        )}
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
              className="mt-1 block w-full rounded-md border border-gray-300 bg-white px-3 py-2 shadow-sm focus:border-indigo-500 focus:outline-none focus:ring-1 focus:ring-indigo-500 sm:text-sm"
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

        {isPanel ? (
          errors.wagerType && <p className="text-xs text-red-600">{errors.wagerType.message}</p>
        ) : (
          <div>
            <label htmlFor="wagerType" className="block text-sm font-medium text-gray-700">Wager Type</label>
            <select
              id="wagerType"
              {...register('wagerType')}
              className="mt-1 block w-full rounded-md border border-gray-300 bg-white px-3 py-2 shadow-sm focus:border-indigo-500 focus:outline-none focus:ring-1 focus:ring-indigo-500 sm:text-sm"
            >
              {PLACEABLE_WAGER_TYPES.map((type) => (
                <option key={type} value={type}>{WAGER_TYPE_LABELS[type]}</option>
              ))}
            </select>
            {errors.wagerType && <p className="mt-1 text-xs text-red-600">{errors.wagerType.message}</p>}
          </div>
        )}

        {wagerType === 'Teaser' && (
          <div>
            <label htmlFor="teaserId" className="block text-sm font-medium text-gray-700">Teaser</label>
            <select
              id="teaserId"
              {...register('teaserId')}
              className="mt-1 block w-full rounded-md border border-gray-300 bg-white px-3 py-2 shadow-sm focus:border-indigo-500 focus:outline-none focus:ring-1 focus:ring-indigo-500 sm:text-sm"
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

        {!isStraight && (
        <div>
          <label htmlFor="riskAmount" className="block text-sm font-medium text-gray-700">Risk Amount ($)</label>
          <input
            id="riskAmount"
            type="number"
            step="0.01"
            {...register('riskAmount')}
            className="mt-1 block w-full rounded-md border border-gray-300 bg-white px-3 py-2 shadow-sm focus:border-indigo-500 focus:outline-none focus:ring-1 focus:ring-indigo-500 sm:text-sm"
          />
          {errors.riskAmount && <p className="mt-1 text-xs text-red-600">{errors.riskAmount.message}</p>}
        </div>
        )}

        <button
          type="submit"
          className="w-full rounded-md bg-indigo-600 px-4 py-2 text-sm font-semibold text-white shadow-sm hover:bg-indigo-700 focus:outline-none focus:ring-2 focus:ring-indigo-500"
        >
          {isStraight && items.length > 1
            ? `Review ${items.length} ${isPanel ? 'Bets' : 'Wagers'}`
            : isPanel ? 'Review Bet' : 'Review Wager'}
        </button>
      </form>
    </div>
  )
}
