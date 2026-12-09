'use strict'

import { usePlayerWagerLimits } from '@/lib/playerQueries'
import { money } from '@/lib/money'

/**
 * The most a player may risk on one straight bet, by market, above the board (the legacy board's
 * "Max Wager | Spread | ML | Total" line). accounts-service keeps one straight maximum for all
 * three. Nothing is shown until the limits are read, nor when there is no limit (0).
 */
export function StraightLimits({ customerId }: { customerId: number }): React.ReactElement | null {
  const { data } = usePlayerWagerLimits(customerId)
  if (!data || data.maxStraightWager <= 0) return null
  const max = money(data.maxStraightWager)

  return (
    <div
      role="group"
      aria-label="Max wager"
      className="flex flex-wrap items-center gap-x-4 gap-y-1 rounded-lg bg-white px-4 py-2 text-sm shadow-sm ring-1 ring-slate-200"
    >
      <span aria-hidden="true" className="text-xs font-semibold uppercase tracking-wide text-slate-500">Max wager</span>
      <dl className="flex flex-wrap gap-x-4">
        {(['Spread', 'Moneyline', 'Total'] as const).map((market) => (
          <div key={market} className="flex gap-1.5">
            <dt className="text-slate-600">{market}</dt>
            <dd className="font-semibold text-slate-900">{max}</dd>
          </div>
        ))}
      </dl>
    </div>
  )
}
