'use strict'

import { useQuery } from '@tanstack/react-query'
import { useParams } from 'react-router-dom'
import { bettingApi } from '@/api/bettingApi'
import { GameBoard } from '@/components/sportsbook/GameBoard'
import { StraightLimits } from '@/components/sportsbook/StraightLimits'
import { useAuthStore } from '@/stores/authStore'

export function GameSelectionPage(): React.ReactElement {
  const { sportId } = useParams<{ sportId: string }>()
  // A player sees its own straight maximums above the board; staff bet for many customers.
  const customerId = useAuthStore((state) => state.customerId)

  const { data, isLoading, isError } = useQuery({
    queryKey: ['games', sportId],
    queryFn: () => bettingApi.getGames({ sportTypeId: Number(sportId), pageSize: 100 }),
    enabled: !!sportId,
  })

  if (isLoading) return <div className="p-8 text-center">Loading games...</div>
  if (isError) return <div className="p-8 text-center text-red-600">Failed to load games.</div>
  if (!data?.items.length) return <div className="p-8 text-center text-gray-500">No games are scheduled for this sport.</div>

  return (
    <div>
      {/* Picks go on the slip: beside the board for a player, the sidebar's Wager Slip for staff. */}
      <div className="mb-4 flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-bold text-slate-900">{data.items[0]?.sportName}</h1>
        {customerId !== null && <StraightLimits customerId={customerId} />}
      </div>
      <GameBoard games={data.items} />
    </div>
  )
}
