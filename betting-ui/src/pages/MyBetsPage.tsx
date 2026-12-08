'use strict'

import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Navigate, useSearchParams } from 'react-router-dom'
import { addDays, addWeeks, eachDayOfInterval, format, isSameDay, startOfWeek } from 'date-fns'
import { bettingApi } from '@/api/bettingApi'
import { WagerTicket } from '@/components/bets/WagerTicket'
import { money, signedMoney } from '@/lib/money'
import { wagerNet } from '@/lib/wagerTypes'
import { useAuthStore } from '@/stores/authStore'
import type { Wager } from '@/types/betting'

/** As many bets as one list asks for (the service's page limit). */
const LIST_SIZE = 200
/** Open bets are re-read this often, so a graded game moves them off the list. */
const OPEN_REFRESH_MS = 30_000

type View = 'open' | 'settled'

/**
 * A player's bets (legacy AlICPlayerPending and AlDailyFigure): the open ones, and the settled
 * ones a week at a time, with what each day came to.
 */
export function MyBetsPage(): React.ReactElement {
  const customerId = useAuthStore((state) => state.customerId)
  const [searchParams, setSearchParams] = useSearchParams()
  const view: View = searchParams.get('view') === 'settled' ? 'settled' : 'open'

  // My Bets is a player's own; staff and agents review wagers elsewhere.
  if (customerId === null) return <Navigate to="/sports" replace />

  return (
    <div>
      <div className="mb-4 flex flex-wrap items-center justify-between gap-4">
        <h1 className="text-2xl font-bold text-slate-900">My Bets</h1>
        <div role="tablist" aria-label="Bets" className="flex rounded-lg bg-white p-1 ring-1 ring-slate-200">
          {(['open', 'settled'] as const).map((tab) => (
            <button
              key={tab}
              type="button"
              role="tab"
              aria-selected={view === tab}
              onClick={() => setSearchParams(tab === 'open' ? {} : { view: tab }, { replace: true })}
              className={`rounded-md px-4 py-1.5 text-sm font-semibold transition-colors ${
                view === tab ? 'bg-slate-900 text-white' : 'text-slate-600 hover:text-slate-900'
              }`}
            >
              {tab === 'open' ? 'Open' : 'Settled'}
            </button>
          ))}
        </div>
      </div>
      {view === 'open' ? <OpenBets customerId={customerId} /> : <SettledBets customerId={customerId} />}
    </div>
  )
}

function OpenBets({ customerId }: { customerId: number }): React.ReactElement {
  const { data, isLoading, isError } = useQuery({
    queryKey: ['myBets', customerId, 'open'],
    queryFn: () => bettingApi.getWagersByCustomer(customerId, { status: 'open', pageSize: LIST_SIZE }),
    refetchInterval: OPEN_REFRESH_MS,
  })

  if (isLoading) return <p className="p-8 text-center text-slate-500">Loading your bets…</p>
  if (isError) return <p className="p-8 text-center text-rose-600">Your bets could not be loaded.</p>
  const wagers = data?.items ?? []
  if (wagers.length === 0) return <p className="rounded-xl bg-white p-8 text-center text-slate-500 ring-1 ring-slate-200">You have no open bets.</p>

  const total = data?.totalCount ?? wagers.length
  const atRisk = wagers.reduce((sum, wager) => sum + wager.riskAmount, 0)
  const toWin = wagers.reduce((sum, wager) => sum + wager.winAmount, 0)
  return (
    <div className="space-y-3">
      <p data-testid="open-summary" className="text-sm text-slate-600">
        {total} open {total === 1 ? 'bet' : 'bets'} · {money(atRisk)} at risk · {money(toWin)} to win
        {total > wagers.length && ` (the latest ${wagers.length} shown)`}
      </p>
      {wagers.map((wager) => (
        <WagerTicket key={wager.id} wager={wager} />
      ))}
    </div>
  )
}

interface DayFigure {
  day: Date
  wagers: Wager[]
  net: number
}

function SettledBets({ customerId }: { customerId: number }): React.ReactElement {
  // Weeks start on Monday, in the player's own time: 0 is this week, -1 the one before.
  const [weekOffset, setWeekOffset] = useState(0)
  const [chosenDay, setChosenDay] = useState<Date | null>(null)
  const weekStart = addWeeks(startOfWeek(new Date(), { weekStartsOn: 1 }), weekOffset)
  const weekEnd = addDays(weekStart, 7)

  const { data, isLoading, isError } = useQuery({
    queryKey: ['myBets', customerId, 'settled', weekStart.toISOString()],
    queryFn: () => bettingApi.getWagersByCustomer(customerId, { status: 'settled', from: weekStart, to: weekEnd, pageSize: LIST_SIZE }),
  })

  const wagers = data?.items ?? []
  const days: DayFigure[] = eachDayOfInterval({ start: weekStart, end: addDays(weekStart, 6) }).map((day) => {
    const dayWagers = wagers.filter((wager) => wager.gradedAt !== null && isSameDay(new Date(wager.gradedAt), day))
    return { day, wagers: dayWagers, net: dayWagers.reduce((sum, wager) => sum + wagerNet(wager), 0) }
  })
  const weekNet = days.reduce((sum, day) => sum + day.net, 0)
  const shownDays = days.filter((day) => day.wagers.length > 0 && (chosenDay === null || isSameDay(day.day, chosenDay))).reverse()

  const goToWeek = (offset: number): void => {
    setWeekOffset(offset)
    setChosenDay(null)
  }

  return (
    <div className="space-y-4">
      <div className="flex items-center justify-between rounded-xl bg-white px-4 py-3 ring-1 ring-slate-200">
        <button type="button" onClick={() => goToWeek(weekOffset - 1)} className="rounded-md px-3 py-1 text-sm font-medium text-slate-700 hover:bg-slate-100">
          ← Previous week
        </button>
        <h2 className="text-sm font-semibold text-slate-900" data-testid="week-label">
          {weekOffset === 0 ? 'This week' : weekOffset === -1 ? 'Last week' : 'Week of'} · {format(weekStart, 'MMM d')} – {format(addDays(weekStart, 6), 'MMM d')}
        </h2>
        <button
          type="button"
          onClick={() => goToWeek(weekOffset + 1)}
          disabled={weekOffset === 0}
          className="rounded-md px-3 py-1 text-sm font-medium text-slate-700 hover:bg-slate-100 disabled:invisible"
        >
          Next week →
        </button>
      </div>

      {isLoading ? (
        <p className="p-8 text-center text-slate-500">Loading your bets…</p>
      ) : isError ? (
        <p className="p-8 text-center text-rose-600">Your bets could not be loaded.</p>
      ) : (
        <>
          <table className="w-full overflow-hidden rounded-xl bg-white text-sm ring-1 ring-slate-200">
            <caption className="sr-only">Daily figures</caption>
            <thead className="bg-slate-800 text-xs uppercase tracking-wide text-slate-200">
              <tr>
                <th scope="col" className="px-4 py-2 text-left">Day</th>
                <th scope="col" className="px-4 py-2 text-right">Bets</th>
                <th scope="col" className="px-4 py-2 text-right">Won / Lost</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {days.map(({ day, wagers: dayWagers, net }) => {
                const chosen = chosenDay !== null && isSameDay(day, chosenDay)
                return (
                  <tr key={day.toISOString()} className={chosen ? 'bg-indigo-50' : undefined}>
                    <th scope="row" className="px-4 py-2 text-left font-medium text-slate-700">
                      {dayWagers.length > 0 ? (
                        <button
                          type="button"
                          aria-pressed={chosen}
                          onClick={() => setChosenDay(chosen ? null : day)}
                          className="text-indigo-700 hover:underline"
                        >
                          {format(day, 'EEEE, MMM d')}
                        </button>
                      ) : (
                        format(day, 'EEEE, MMM d')
                      )}
                    </th>
                    <td className="px-4 py-2 text-right text-slate-600">{dayWagers.length}</td>
                    <td className={`px-4 py-2 text-right font-semibold ${net > 0 ? 'text-emerald-700' : net < 0 ? 'text-rose-700' : 'text-slate-500'}`}>
                      {signedMoney(net)}
                    </td>
                  </tr>
                )
              })}
            </tbody>
            <tfoot className="bg-slate-50">
              <tr>
                <th scope="row" className="px-4 py-2 text-left font-semibold text-slate-900">Week</th>
                <td className="px-4 py-2 text-right text-slate-600">{wagers.length}</td>
                <td data-testid="week-net" className={`px-4 py-2 text-right font-bold ${weekNet > 0 ? 'text-emerald-700' : weekNet < 0 ? 'text-rose-700' : 'text-slate-700'}`}>
                  {signedMoney(weekNet)}
                </td>
              </tr>
            </tfoot>
          </table>
          {data && data.totalCount > wagers.length && (
            <p className="text-xs text-slate-500">This week has more settled bets than one list shows: the figures count the latest {wagers.length}.</p>
          )}

          {shownDays.length === 0 ? (
            <p className="rounded-xl bg-white p-8 text-center text-slate-500 ring-1 ring-slate-200">No bets were settled this week.</p>
          ) : (
            shownDays.map(({ day, wagers: dayWagers }) => (
              <section key={day.toISOString()} aria-label={format(day, 'EEEE, MMM d')} className="space-y-3">
                <h3 className="text-sm font-semibold uppercase tracking-wide text-slate-500">{format(day, 'EEEE, MMM d')}</h3>
                {dayWagers.map((wager) => (
                  <WagerTicket key={wager.id} wager={wager} />
                ))}
              </section>
            ))
          )}
        </>
      )}
    </div>
  )
}
