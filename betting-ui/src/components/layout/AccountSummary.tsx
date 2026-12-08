'use strict'

import { Link } from 'react-router-dom'
import { money } from '@/lib/money'
import { usePlayerAccount } from '@/lib/playerQueries'

/** The player's balance, pending and available in the top bar (legacy SiteFunctions header). */
export function AccountSummary({ customerId }: { customerId: number }): React.ReactElement {
  const { data, isError } = usePlayerAccount(customerId)

  if (isError) {
    return <span className="text-xs text-slate-400">Balance unavailable</span>
  }
  const figure = (amount: number | undefined): string => (amount === undefined ? '…' : money(amount))
  return (
    <Link to="/account" className="flex gap-4 rounded-md px-3 py-1 text-xs hover:bg-slate-800">
      <span className="flex flex-col leading-tight">
        <span className="text-slate-400">Balance</span>
        <span data-testid="summary-balance" className="font-semibold text-white">{figure(data?.balance.currentBalance)}</span>
      </span>
      <span className="flex flex-col leading-tight">
        <span className="text-slate-400">Pending</span>
        <span data-testid="summary-pending" className="font-semibold text-white">{figure(data?.balance.pendingWagerBalance)}</span>
      </span>
      <span className="flex flex-col leading-tight">
        <span className="text-slate-400">Available</span>
        <span data-testid="summary-available" className="font-semibold text-emerald-400">{figure(data?.balance.availableCredit)}</span>
      </span>
    </Link>
  )
}
