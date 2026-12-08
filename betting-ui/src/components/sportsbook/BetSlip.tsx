'use strict'

import { WagerSlip } from '@/components/WagerSlip'
import { useWagerDraftStore } from '@/stores/wagerDraftStore'

/** The player's bet slip beside the board (or in the drawer on a phone). */
export function BetSlip({ onClose }: { onClose?: () => void }): React.ReactElement {
  const pickCount = useWagerDraftStore((state) => state.items.length)
  const clearDraft = useWagerDraftStore((state) => state.clearDraft)

  return (
    <section aria-label="Bet slip" className="rounded-xl bg-white shadow-sm ring-1 ring-slate-200">
      <header className="flex items-center justify-between rounded-t-xl bg-slate-900 px-4 py-3 text-white">
        <h2 className="text-sm font-bold uppercase tracking-wide">
          Bet Slip
          {pickCount > 0 && <span className="ml-2 rounded-full bg-emerald-500 px-2 py-0.5 text-xs">{pickCount}</span>}
        </h2>
        <div className="flex items-center gap-3 text-xs">
          {pickCount > 0 && (
            <button type="button" onClick={clearDraft} className="text-slate-300 hover:text-white">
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
      <div className="p-4">
        {pickCount === 0 ? (
          <p className="py-6 text-center text-sm text-slate-500">Pick a price on the board to add it to your slip.</p>
        ) : (
          <WagerSlip variant="panel" />
        )}
      </div>
    </section>
  )
}
