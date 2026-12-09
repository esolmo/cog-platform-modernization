'use strict'

import { useState } from 'react'
import { Link, NavLink, Outlet, useLocation } from 'react-router-dom'
import { AccountSummary } from '@/components/layout/AccountSummary'
import { BetSlip } from '@/components/sportsbook/BetSlip'
import { SportTabs } from '@/components/sportsbook/SportTabs'
import { useMediaQuery } from '@/lib/useMediaQuery'
import { useSignOut } from '@/lib/useSignOut'
import { useAuthStore } from '@/stores/authStore'
import { useWagerDraftStore } from '@/stores/wagerDraftStore'

/** Where a bet just placed says so (set by the confirmation page). */
interface PlacedState {
  placedWagerId?: number
  /** Several straights placed together. */
  placedWagerIds?: number[]
}

/**
 * The sportsbook a player (customer login) sees: a top bar, the sports as tabs, the board, and the
 * bet slip on the right (a drawer opened from the bottom bar on a phone). Staff and agents keep
 * MainLayout.
 */
export function PlayerLayout(): React.ReactElement {
  const loginName = useAuthStore((state) => state.loginName)
  const customerId = useAuthStore((state) => state.customerId)
  const signOut = useSignOut()
  const location = useLocation()
  const pickCount = useWagerDraftStore((state) => state.items.length)
  const isWide = useMediaQuery('(min-width: 1024px)', true)
  // The drawer is open on the page it was opened on: going on to another page closes it.
  const [drawerOpenAt, setDrawerOpenAt] = useState<string | null>(null)
  const drawerOpen = drawerOpenAt === location.pathname
  // The slip pages (/wager/...) are the slip itself: no second one beside them.
  const onSlipPage = location.pathname.startsWith('/wager/')
  const placed = location.state as PlacedState | null
  const placedIds = placed?.placedWagerIds ?? (placed?.placedWagerId === undefined ? [] : [placed.placedWagerId])

  return (
    <div className="min-h-screen bg-slate-100">
      <header className="bg-slate-900 text-white">
        <div className="mx-auto flex max-w-7xl items-center justify-between gap-4 px-4 py-3">
          <Link to="/sports" className="flex items-center gap-2">
            <span className="rounded-md bg-emerald-500 px-2 py-1 text-sm font-black tracking-wider text-slate-900">COG</span>
            <span className="text-lg font-bold tracking-wide">Sportsbook</span>
          </Link>
          <nav aria-label="Main" className="flex items-center gap-4 text-sm">
            <NavLink to="/sports" className={({ isActive }) => (isActive ? 'font-semibold text-white' : 'text-slate-300 hover:text-white')}>
              Sports
            </NavLink>
            <NavLink to="/bets" className={({ isActive }) => (isActive ? 'font-semibold text-white' : 'text-slate-300 hover:text-white')}>
              My Bets
            </NavLink>
            <NavLink to="/account" className={({ isActive }) => (isActive ? 'font-semibold text-white' : 'text-slate-300 hover:text-white')}>
              Account
            </NavLink>
            {customerId !== null && (
              <span className="hidden md:block">
                <AccountSummary customerId={customerId} />
              </span>
            )}
            {loginName && <span className="hidden text-slate-400 sm:inline">{loginName}</span>}
            <button type="button" onClick={signOut} className="rounded-md px-3 py-1.5 text-slate-300 ring-1 ring-slate-600 hover:bg-slate-800 hover:text-white">
              Sign out
            </button>
          </nav>
        </div>
      </header>
      <SportTabs />

      {placedIds.length > 0 && (
        <div role="status" className="mx-auto mt-4 max-w-7xl px-4">
          <p className="rounded-lg bg-emerald-50 px-4 py-3 text-sm font-medium text-emerald-800 ring-1 ring-emerald-200">
            {placedIds.length === 1 ? `Bet #${placedIds[0]} placed.` : `${placedIds.length} bets placed: ${placedIds.map((id) => `#${id}`).join(', ')}.`}{' '}
            <Link to="/bets" className="underline hover:text-emerald-950">
              See your open bets
            </Link>
          </p>
        </div>
      )}

      <div className="mx-auto flex max-w-7xl gap-6 px-4 py-6 pb-24 lg:pb-6">
        <main className="min-w-0 flex-1">
          <Outlet />
        </main>
        {!onSlipPage && isWide && (
          <aside className="w-80 shrink-0">
            <div className="sticky top-4">
              <BetSlip />
            </div>
          </aside>
        )}
      </div>

      {!onSlipPage && !isWide && (
        <>
          <button
            type="button"
            onClick={() => setDrawerOpenAt(location.pathname)}
            className="fixed inset-x-0 bottom-0 z-10 flex items-center justify-center gap-2 bg-slate-900 py-4 text-sm font-bold uppercase tracking-wide text-white"
          >
            Bet Slip
            <span className="rounded-full bg-emerald-500 px-2 py-0.5 text-xs">{pickCount}</span>
          </button>
          {drawerOpen && (
            <div
              role="dialog"
              aria-modal="true"
              aria-label="Bet slip"
              onKeyDown={(event) => {
                if (event.key === 'Escape') setDrawerOpenAt(null)
              }}
              className="fixed inset-0 z-20 flex flex-col justify-end bg-slate-900/50">
              <div className="max-h-[85vh] overflow-y-auto rounded-t-2xl bg-slate-100 p-2">
                <BetSlip onClose={() => setDrawerOpenAt(null)} />
              </div>
            </div>
          )}
        </>
      )}
    </div>
  )
}
