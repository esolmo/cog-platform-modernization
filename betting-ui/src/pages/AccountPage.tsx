'use strict'

import { Link, Navigate } from 'react-router-dom'
import { money, signedMoney } from '@/lib/money'
import { usePlayerAccount, useSettledWeek, weekStart } from '@/lib/playerQueries'
import { wagerNet } from '@/lib/wagerTypes'
import { useAuthStore } from '@/stores/authStore'

function Figure({ label, value, note, testId }: { label: string; value: string; note?: string; testId: string }): React.ReactElement {
  return (
    <div className="rounded-xl bg-white p-4 ring-1 ring-slate-200">
      <dt className="text-xs font-semibold uppercase tracking-wide text-slate-500">{label}</dt>
      <dd data-testid={testId} className="mt-1 text-xl font-bold text-slate-900">{value}</dd>
      {note && <dd className="mt-0.5 text-xs text-slate-500">{note}</dd>}
    </div>
  )
}

/** The player's account (legacy AlDetails): balance, pending, available, limits and this week. */
export function AccountPage(): React.ReactElement {
  const customerId = useAuthStore((state) => state.customerId)
  if (customerId === null) return <Navigate to="/sports" replace />
  return <PlayerAccountDetails customerId={customerId} />
}

function PlayerAccountDetails({ customerId }: { customerId: number }): React.ReactElement {
  const account = usePlayerAccount(customerId)
  const week = useSettledWeek(customerId, weekStart())

  const weekly = week.data ? signedMoney(week.data.items.reduce((sum, wager) => sum + wagerNet(wager), 0)) : week.isError ? '—' : '…'

  return (
    <div className="space-y-4">
      <h1 className="text-2xl font-bold text-slate-900">Account</h1>
      {account.isLoading ? (
        <p className="p-8 text-center text-slate-500">Loading your account…</p>
      ) : account.isError || !account.data ? (
        <p className="p-8 text-center text-rose-600">Your account could not be loaded.</p>
      ) : (
        <>
          <p className="text-sm text-slate-600">
            {account.data.loginName} · {account.data.status}
          </p>
          <dl className="grid grid-cols-2 gap-3 sm:grid-cols-3">
            <Figure label="Balance" value={money(account.data.balance.currentBalance)} testId="account-balance" />
            <Figure
              label="Pending"
              value={money(account.data.balance.pendingWagerBalance)}
              note={`${account.data.balance.pendingWagerCount} open ${account.data.balance.pendingWagerCount === 1 ? 'bet' : 'bets'}`}
              testId="account-pending"
            />
            <Figure label="Available" value={money(account.data.balance.availableCredit)} testId="account-available" />
            <Figure label="Credit limit" value={money(account.data.balance.creditLimit)} testId="account-credit" />
            <Figure label="Wager limit" value={money(account.data.balance.wagerLimit)} note="The most one bet may risk" testId="account-wager-limit" />
            <Figure label="This week" value={weekly} note="Settled bets since Monday" testId="account-week" />
            {account.data.balance.freePlayBalance > 0 && (
              <Figure label="Free play" value={money(account.data.balance.freePlayBalance)} testId="account-free-play" />
            )}
          </dl>
        </>
      )}
      <p className="text-sm">
        <Link to="/bets" className="text-indigo-700 hover:underline">Open bets</Link>
        {' · '}
        <Link to="/bets?view=settled" className="text-indigo-700 hover:underline">This week&apos;s settled bets</Link>
      </p>
    </div>
  )
}
