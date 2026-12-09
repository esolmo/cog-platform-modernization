'use strict'

import { useQuery } from '@tanstack/react-query'
import { Link, Navigate, useSearchParams } from 'react-router-dom'
import { format } from 'date-fns'
import { accountsApi } from '@/api/accountsApi'
import { RangeFilter } from '@/components/reports/RangeFilter'
import { money, signedMoney } from '@/lib/money'
import { LIST_SIZE } from '@/lib/playerQueries'
import { parseReportRange, reportRangeStart, type ReportRange } from '@/lib/reportRanges'
import { useAuthStore } from '@/stores/authStore'
import type { AccountTransaction, TransactionType } from '@/types/account'

const ACCOUNT_ACTIVITY_KEY = 'accountActivity'

/** The periods the activity report offers (legacy All Activity and Non-Wager Actions). */
const ACTIVITY_RANGES = ['week', '4w', '90d'] as const satisfies readonly ReportRange[]

type ActivityKind = 'all' | 'non-wager'

const TYPE_LABELS: Record<TransactionType, string> = {
  Wire: 'Wire',
  Cash: 'Cash',
  Check: 'Check',
  BankTransfer: 'Bank transfer',
  FreePlay: 'Free play',
  CreditAdjustment: 'Credit adjustment',
  WagerSettlement: 'Wager',
  Reversal: 'Reversal',
  CasinoAdjustment: 'Casino',
  ManualCorrection: 'Correction',
}

/** What a transaction did to the balance: credits add, debits take away. */
function transactionNet(transaction: Pick<AccountTransaction, 'code' | 'amount'>): number {
  return transaction.code === 'Credit' ? transaction.amount : -transaction.amount
}

const netClass = (net: number): string => (net > 0 ? 'text-emerald-700' : net < 0 ? 'text-rose-700' : 'text-slate-600')

/**
 * The player's account activity (legacy AlDetails "All Activity" and "Non-Wager Actions"): every
 * posting to the balance in a period, or only the deposits, withdrawals and adjustments.
 */
export function ActivityPage(): React.ReactElement {
  const customerId = useAuthStore((state) => state.customerId)
  const [searchParams, setSearchParams] = useSearchParams()
  const kind: ActivityKind = searchParams.get('kind') === 'non-wager' ? 'non-wager' : 'all'
  const range = parseReportRange(searchParams.get('range'), ACTIVITY_RANGES, 'week')

  if (customerId === null) return <Navigate to="/sports" replace />

  const choose = (next: { kind?: ActivityKind; range?: ReportRange }): void => {
    const nextKind = next.kind ?? kind
    setSearchParams({ ...(nextKind === 'non-wager' ? { kind: nextKind } : {}), range: next.range ?? range }, { replace: true })
  }

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <Link to="/account" className="text-sm text-indigo-700 hover:underline">← Account</Link>
          <h1 className="text-2xl font-bold text-slate-900">Account activity</h1>
        </div>
        <div role="tablist" aria-label="Activity" className="flex rounded-lg bg-white p-1 ring-1 ring-slate-200">
          {(['all', 'non-wager'] as const).map((tab) => (
            <button
              key={tab}
              type="button"
              role="tab"
              aria-selected={kind === tab}
              onClick={() => choose({ kind: tab })}
              className={`rounded-md px-4 py-1.5 text-sm font-semibold transition-colors ${
                kind === tab ? 'bg-slate-900 text-white' : 'text-slate-600 hover:text-slate-900'
              }`}
            >
              {tab === 'all' ? 'All activity' : 'Non-wager'}
            </button>
          ))}
        </div>
      </div>
      <RangeFilter label="Period" ranges={ACTIVITY_RANGES} value={range} onChange={(next) => choose({ range: next })} />
      <ActivityList customerId={customerId} kind={kind} range={range} />
    </div>
  )
}

function ActivityList({ customerId, kind, range }: { customerId: number; kind: ActivityKind; range: ReportRange }): React.ReactElement {
  const from = reportRangeStart(range)
  const excludeWagers = kind === 'non-wager'
  const { data, isLoading, isError } = useQuery({
    queryKey: [ACCOUNT_ACTIVITY_KEY, customerId, kind, from.toISOString()],
    queryFn: () => accountsApi.getTransactions(customerId, { from, excludeWagers, pageSize: LIST_SIZE }),
  })

  if (isLoading) return <p className="p-8 text-center text-slate-500">Loading your activity…</p>
  if (isError) return <p className="p-8 text-center text-rose-600">Your activity could not be loaded.</p>
  const transactions = data?.items ?? []
  if (transactions.length === 0) {
    return (
      <p className="rounded-xl bg-white p-8 text-center text-slate-500 ring-1 ring-slate-200">
        {excludeWagers ? 'No deposits, withdrawals or adjustments in this period.' : 'No activity in this period.'}
      </p>
    )
  }

  const total = data?.totalCount ?? transactions.length
  const net = transactions.reduce((sum, transaction) => sum + transactionNet(transaction), 0)
  return (
    <div className="space-y-3">
      <p data-testid="activity-summary" className="text-sm text-slate-600">
        {total} {total === 1 ? 'transaction' : 'transactions'} · <span className={`font-semibold ${netClass(net)}`}>{signedMoney(net)}</span>
        {total > transactions.length ? ` net of the latest ${transactions.length} shown` : ' net'}
      </p>
      <div className="overflow-x-auto rounded-xl bg-white ring-1 ring-slate-200">
        <table className="w-full text-sm">
          <caption className="sr-only">Transactions</caption>
          <thead className="bg-slate-800 text-xs uppercase tracking-wide text-slate-200">
            <tr>
              <th scope="col" className="px-4 py-2 text-left">Date</th>
              <th scope="col" className="px-4 py-2 text-left">Type</th>
              <th scope="col" className="px-4 py-2 text-left">Description</th>
              <th scope="col" className="px-4 py-2 text-right">Amount</th>
              <th scope="col" className="px-4 py-2 text-right">Balance</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-slate-100">
            {transactions.map((transaction) => {
              const amount = transactionNet(transaction)
              return (
                <tr key={transaction.id}>
                  <td className="whitespace-nowrap px-4 py-2 text-slate-700">{format(new Date(transaction.transactionDate), 'EEE MMM d, h:mm a')}</td>
                  <td className="px-4 py-2 text-slate-700">{TYPE_LABELS[transaction.type] ?? transaction.type}</td>
                  <td className="px-4 py-2 text-slate-600">{transaction.description ?? '—'}</td>
                  <td className={`whitespace-nowrap px-4 py-2 text-right font-semibold ${netClass(amount)}`}>{signedMoney(amount)}</td>
                  <td className="whitespace-nowrap px-4 py-2 text-right text-slate-700">{money(transaction.balanceAfter)}</td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
    </div>
  )
}
