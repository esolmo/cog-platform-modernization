'use strict'

import { Link } from 'react-router-dom'
import { WagerSlip } from '@/components/WagerSlip'
import { useAuthStore } from '@/stores/authStore'
import { useWagerDraftStore } from '@/stores/wagerDraftStore'

/** The wager slip as a page: where staff and agents name the customer and bet the plays picked. */
export function WagerEntryPage(): React.ReactElement {
  const isPlayer = useAuthStore((state) => state.customerId !== null)
  const pickCount = useWagerDraftStore((state) => state.items.length)

  if (pickCount === 0) {
    return (
      <div className="p-8 text-center text-gray-500">
        No games selected.{' '}
        <Link to="/sports" className="text-blue-600 underline">
          Pick a game
        </Link>
      </div>
    )
  }

  return (
    <div className="p-6 max-w-lg mx-auto">
      <h1 className="text-2xl font-bold text-gray-900 mb-6">{isPlayer ? 'Place Bet' : 'Create Wager'}</h1>
      <WagerSlip />
    </div>
  )
}
