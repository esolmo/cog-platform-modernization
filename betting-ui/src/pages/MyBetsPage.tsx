'use strict'

import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Navigate, useSearchParams } from 'react-router-dom'
import { addDays, eachDayOfInterval, eachWeekOfInterval, format, isSameDay } from 'date-fns'
import { bettingApi } from '@/api/bettingApi'
import { WagerTicket } from '@/components/bets/WagerTicket'
import { RangeFilter } from '@/components/reports/RangeFilter'
import { money, signedMoney } from '@/lib/money'
import { LIST_SIZE, MY_BETS_KEY, useSettledWeek, weekStart as startOfWeekAt } from '@/lib/playerQueries'
import { parseReportRange, reportRangeStart, REPORT_RANGE_LABELS } from '@/lib/reportRanges'
import { wagerNet } from '@/lib/wagerTypes'
import { useAuthStore } from '@/stores/authStore'
import type { Wager } from '@/types/betting'

/** Open bets are re-read this often, so a graded game moves them off the list. */
const OPEN_REFRESH_MS = 30_000

type View = 'open' | 'settled'

/** Open bets by when they were placed (legacy Pending Wagers: Today, This Week, All Pending). */
const OPEN_RANGES = ['today', 'week', 'all'] as const
type OpenRange = (typeof OPEN_RANGES)[number]

/** Settled bets by when they were graded (legacy Graded Wagers): a week at a time, or a longer stretch. */
const SETTLED_RANGES = ['week', '4w', '90d'] as const
type SettledRange = (typeof SETTLED_RANGES)[number]

/**
 * A player's bets (legacy AlICPlayerPending and AlDailyFigure): the open ones, today's, this
 * week's or all; and the settled ones a week at a time, with what each day came to, or over the
 * last four weeks or 90 days, week by week. `?view=settled` and `?range=` pick them, so the
 * account page's reports link straight to each.
 */
export function MyBetsPage(): React.ReactElement {
  const customerId = useAuthStore((state) => state.customerId)
  const [searchParams, setSearchParams] = useSearchParams()
  const view: View = searchParams.get('view') === 'settled' ? 'settled' : 'open'
  const rangeParam = searchParams.get('range')
  const chooseRange = (range: string, fallback: string): void =>
    setSearchParams({ ...(view === 'settled' ? { view } : {}), ...(range === fallback ? {} : { range }) }, { replace: true })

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
      {view === 'open' ? (
        <OpenBets customerId={customerId} range={parseReportRange(rangeParam, ['today', 'week'], 'all')} onRange={(range) => chooseRange(range, 'all')} />
      ) : (
        <SettledReport customerId={customerId} range={parseReportRange(rangeParam, ['4w', '90d'], 'week')} onRange={(range) => chooseRange(range, 'week')} />
      )}
    </div>
  )
}

function OpenBets({ customerId, range, onRange }: { customerId: number; range: OpenRange; onRange: (range: OpenRange) => void }): React.ReactElement {
  return (
    <div className="space-y-3">
      <RangeFilter label="Placed" ranges={OPEN_RANGES} value={range} onChange={onRange} />
      <OpenBetList customerId={customerId} range={range} />
    </div>
  )
}

function OpenBetList({ customerId, range }: { customerId: number; range: OpenRange }): React.ReactElement {
  const from = range === 'all' ? null : reportRangeStart(range)
  const { data, isLoading, isError } = useQuery({
    queryKey: [MY_BETS_KEY, customerId, 'open', from?.toISOString() ?? 'all'],
    queryFn: () => bettingApi.getWagersByCustomer(customerId, { status: 'open', ...(from ? { from } : {}), pageSize: LIST_SIZE }),
    refetchInterval: OPEN_REFRESH_MS,
  })

  if (isLoading) return <p className="p-8 text-center text-slate-500">Loading your bets…</p>
  if (isError) return <p className="p-8 text-center text-rose-600">Your bets could not be loaded.</p>
  const wagers = data?.items ?? []
  if (wagers.length === 0) {
    return (
      <p className="rounded-xl bg-white p-8 text-center text-slate-500 ring-1 ring-slate-200">
        {range === 'all' ? 'You have no open bets.' : `You placed no bets still open ${range === 'today' ? 'today' : 'this week'}.`}
      </p>
    )
  }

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

function SettledReport({ customerId, range, onRange }: { customerId: number; range: SettledRange; onRange: (range: SettledRange) => void }): React.ReactElement {
  return (
    <div className="space-y-4">
      <RangeFilter label="Graded" ranges={SETTLED_RANGES} value={range} onChange={onRange} />
      {range === 'week' ? <SettledBets customerId={customerId} /> : <SettledStretch customerId={customerId} range={range} />}
    </div>
  )
}

function SettledBets({ customerId }: { customerId: number }): React.ReactElement {
  // Weeks start on Monday, in the player's own time: 0 is this week, -1 the one before.
  const [weekOffset, setWeekOffset] = useState(0)
  const [chosenDay, setChosenDay] = useState<Date | null>(null)
  const weekStart = startOfWeekAt(weekOffset)
  const { data, isLoading, isError } = useSettledWeek(customerId, weekStart)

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

interface WeekFigure {
  start: Date
  wagers: Wager[]
  net: number
}

/** The bets settled over the last four weeks or 90 days: what each week came to, then the bets. */
function SettledStretch({ customerId, range }: { customerId: number; range: Exclude<SettledRange, 'week'> }): React.ReactElement {
  const from = reportRangeStart(range)
  const { data, isLoading, isError } = useQuery({
    queryKey: [MY_BETS_KEY, customerId, 'settled', range, from.toISOString()],
    queryFn: () => bettingApi.getWagersByCustomer(customerId, { status: 'settled', from, pageSize: LIST_SIZE }),
  })

  if (isLoading) return <p className="p-8 text-center text-slate-500">Loading your bets…</p>
  if (isError) return <p className="p-8 text-center text-rose-600">Your bets could not be loaded.</p>

  const wagers = data?.items ?? []
  const weeks: WeekFigure[] = eachWeekOfInterval({ start: from, end: new Date() }, { weekStartsOn: 1 })
    .reverse()
    .map((start) => {
      const end = addDays(start, 7)
      const weekWagers = wagers.filter((wager) => {
        if (wager.gradedAt === null) return false
        const graded = new Date(wager.gradedAt)
        return graded >= start && graded < end
      })
      return { start, wagers: weekWagers, net: weekWagers.reduce((sum, wager) => sum + wagerNet(wager), 0) }
    })
  const totalNet = weeks.reduce((sum, week) => sum + week.net, 0)
  const label = REPORT_RANGE_LABELS[range]

  return (
    <>
      <table className="w-full overflow-hidden rounded-xl bg-white text-sm ring-1 ring-slate-200">
        <caption className="sr-only">Weekly figures</caption>
        <thead className="bg-slate-800 text-xs uppercase tracking-wide text-slate-200">
          <tr>
            <th scope="col" className="px-4 py-2 text-left">Week of</th>
            <th scope="col" className="px-4 py-2 text-right">Bets</th>
            <th scope="col" className="px-4 py-2 text-right">Won / Lost</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-slate-100">
          {weeks.map(({ start, wagers: weekWagers, net }) => (
            <tr key={start.toISOString()}>
              <th scope="row" className="px-4 py-2 text-left font-medium text-slate-700">
                {format(start, 'MMM d')} – {format(addDays(start, 6), 'MMM d')}
              </th>
              <td className="px-4 py-2 text-right text-slate-600">{weekWagers.length}</td>
              <td className={`px-4 py-2 text-right font-semibold ${net > 0 ? 'text-emerald-700' : net < 0 ? 'text-rose-700' : 'text-slate-500'}`}>
                {signedMoney(net)}
              </td>
            </tr>
          ))}
        </tbody>
        <tfoot className="bg-slate-50">
          <tr>
            <th scope="row" className="px-4 py-2 text-left font-semibold text-slate-900">{label}</th>
            <td className="px-4 py-2 text-right text-slate-600">{wagers.length}</td>
            <td data-testid="stretch-net" className={`px-4 py-2 text-right font-bold ${totalNet > 0 ? 'text-emerald-700' : totalNet < 0 ? 'text-rose-700' : 'text-slate-700'}`}>
              {signedMoney(totalNet)}
            </td>
          </tr>
        </tfoot>
      </table>
      {data && data.totalCount > wagers.length && (
        <p className="text-xs text-slate-500">More bets were settled than one list shows: the figures count the latest {wagers.length}.</p>
      )}
      {wagers.length === 0 ? (
        <p className="rounded-xl bg-white p-8 text-center text-slate-500 ring-1 ring-slate-200">No bets were settled in this period.</p>
      ) : (
        <div className="space-y-3">
          {wagers.map((wager) => (
            <WagerTicket key={wager.id} wager={wager} />
          ))}
        </div>
      )}
    </>
  )
}
