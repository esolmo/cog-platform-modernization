'use strict'

import { PLACEABLE_WAGER_TYPES, WAGER_TYPE_LABELS } from '@/lib/wagerTypes'
import { useWagerDraftStore } from '@/stores/wagerDraftStore'

/**
 * The bet types as tabs at the top of the slip, picked before or after the plays (the legacy
 * site's Straights / Parlays / Teasers menu). The choice is the draft's, so the slip below and the
 * confirmation follow it.
 */
export function BetTypePicker(): React.ReactElement {
  const wagerType = useWagerDraftStore((state) => state.wagerType)
  const setWagerType = useWagerDraftStore((state) => state.setWagerType)

  return (
    <fieldset>
      <legend className="sr-only">Bet type</legend>
      <div className="grid grid-cols-3 gap-1 rounded-lg bg-slate-100 p-1">
        {PLACEABLE_WAGER_TYPES.map((type) => (
          <label
            key={type}
            className={`cursor-pointer rounded-md px-1 py-1.5 text-center text-xs font-semibold transition-colors focus-within:ring-2 focus-within:ring-indigo-500 ${
              wagerType === type ? 'bg-white text-indigo-700 shadow-sm' : 'text-slate-600 hover:text-slate-900'
            }`}
          >
            <input
              type="radio"
              name="betType"
              value={type}
              checked={wagerType === type}
              onChange={() => setWagerType(type)}
              className="sr-only"
            />
            {WAGER_TYPE_LABELS[type]}
          </label>
        ))}
      </div>
    </fieldset>
  )
}
