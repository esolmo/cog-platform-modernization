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
      <Reporting />
    </div>
  )
}

interface Report {
  label: string
  links: { text: string; to: string }[]
}

/** The account page's reports, as the legacy AlDetails "Reporting" box lists them. */
const REPORTS: Report[] = [
  {
    label: 'All activity',
    links: [
      { text: 'This week', to: '/account/activity?range=week' },
      { text: 'Last 4 weeks', to: '/account/activity?range=4w' },
      { text: 'Last 90 days', to: '/account/activity?range=90d' },
    ],
  },
  {
    label: 'Non-wager actions',
    links: [
      { text: 'Last 4 weeks', to: '/account/activity?kind=non-wager&range=4w' },
      { text: 'Last 90 days', to: '/account/activity?kind=non-wager&range=90d' },
    ],
  },
  {
    label: 'Pending wagers',
    links: [
      { text: 'Today', to: '/bets?range=today' },
      { text: 'This week', to: '/bets?range=week' },
      { text: 'All pending', to: '/bets' },
    ],
  },
  {
    label: 'Graded wagers',
    links: [
      { text: 'This week', to: '/bets?view=settled' },
      { text: 'Last 4 weeks', to: '/bets?view=settled&range=4w' },
      { text: 'Last 90 days', to: '/bets?view=settled&range=90d' },
    ],
  },
]

function Reporting(): React.ReactElement {
  return (
    <section aria-labelledby="reporting-heading" className="rounded-xl bg-white ring-1 ring-slate-200">
      <h2 id="reporting-heading" className="rounded-t-xl bg-slate-800 px-4 py-2 text-sm font-semibold text-white">Reporting</h2>
      <dl className="divide-y divide-slate-100">
        {REPORTS.map((report) => (
          <div key={report.label} className="flex flex-wrap items-center gap-x-4 gap-y-2 px-4 py-3">
            <dt className="w-40 text-sm font-medium text-slate-700">{report.label}</dt>
            <dd className="flex flex-wrap gap-2">
              {report.links.map((link) => (
                <Link
                  key={link.to}
                  to={link.to}
                  aria-label={`${report.label}: ${link.text}`}
                  className="rounded-md bg-slate-100 px-3 py-1 text-xs font-semibold text-slate-700 ring-1 ring-slate-200 hover:bg-slate-900 hover:text-white"
                >
                  {link.text}
                </Link>
              ))}
            </dd>
          </div>
        ))}
      </dl>
    </section>
  )
}
