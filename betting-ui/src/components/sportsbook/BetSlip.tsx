'use strict'

import { WagerSlip } from '@/components/WagerSlip'
import { usePlayerWagerLimits } from '@/lib/playerQueries'
import { betTypeHint } from '@/lib/wagerTypes'
import { useAuthStore } from '@/stores/authStore'
import { useWagerDraftStore } from '@/stores/wagerDraftStore'
import { BetTypePicker } from './BetTypePicker'

/**
 * The player's bet slip beside the board (or in the drawer on a phone): the bet type, how it is
 * played and its maximum, then the picks and the amount.
 */
export function BetSlip({ onClose }: { onClose?: () => void }): React.ReactElement {
  const pickCount = useWagerDraftStore((state) => state.items.length)
  const wagerType = useWagerDraftStore((state) => state.wagerType)
  const clearPicks = useWagerDraftStore((state) => state.clearPicks)
  const customerId = useAuthStore((state) => state.customerId)
  // Without the limits the hint still says how the bet is played; the server enforces them anyway.
  const limits = usePlayerWagerLimits(customerId)

  return (
    <section aria-label="Bet slip" className="rounded-xl bg-white shadow-sm ring-1 ring-slate-200">
      <header className="flex items-center justify-between rounded-t-xl bg-slate-900 px-4 py-3 text-white">
        <h2 className="text-sm font-bold uppercase tracking-wide">
          Bet Slip
          {pickCount > 0 && <span className="ml-2 rounded-full bg-emerald-500 px-2 py-0.5 text-xs">{pickCount}</span>}
        </h2>
        <div className="flex items-center gap-3 text-xs">
          {pickCount > 0 && (
            <button type="button" onClick={clearPicks} className="text-slate-300 hover:text-white">
              Clear
            </button>
          )}
          {onClose && (
            // Only in the drawer, which opens on it: Escape and Tab start there.
            <button type="button" onClick={onClose} autoFocus aria-label="Close bet slip" className="text-lg leading-none text-slate-300 hover:text-white">
              ×
            </button>
          )}
        </div>
      </header>
      <div className="space-y-4 p-4">
        <div className="space-y-2">
          <BetTypePicker />
          <p className="text-xs text-slate-500" data-testid="bet-type-hint">{betTypeHint(wagerType, limits.data)}</p>
        </div>
        {pickCount === 0 ? (
          <p className="py-6 text-center text-sm text-slate-500">Pick a price on the board to add it to your slip.</p>
        ) : (
          <WagerSlip variant="panel" />
        )}
      </div>
    </section>
  )
}
