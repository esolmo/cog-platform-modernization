'use strict'

import { useQuery } from '@tanstack/react-query'
import { Link, Navigate, useLocation } from 'react-router-dom'
import { bettingApi } from '@/api/bettingApi'
import { useAuthStore } from '@/stores/authStore'

export function SportSelectionPage(): React.ReactElement {
  const isPlayer = useAuthStore((s) => s.customerId !== null)
  const location = useLocation()
  const { data: sports, isLoading, isError } = useQuery({
    queryKey: ['sports'],
    queryFn: bettingApi.getSportTypes,
    staleTime: 5 * 60_000,
  })

  if (isLoading) return <div className="p-8 text-center">Loading sports...</div>
  if (isError) return <div className="p-8 text-center text-red-600">Failed to load sports. Please try again.</div>
  if (!sports?.length) return <div className="p-8 text-center text-gray-500">No sports are open for betting.</div>

  // A player's sports are the tabs over the board: open the first one (keeping what the page was
  // told, such as the bet just placed).
  if (isPlayer) return <Navigate to={`/sports/${sports[0]?.id}/games`} replace state={location.state} />

  return (
    <div className="p-6">
      <h1 className="text-2xl font-bold text-gray-900 mb-6">Select Sport</h1>
      <div className="grid grid-cols-2 gap-4 sm:grid-cols-3 md:grid-cols-4">
        {sports.map((sport) => (
          <Link
            key={sport.id}
            to={`/sports/${sport.id}/games`}
            data-testid="sport-card"
            className="flex items-center justify-center rounded-lg border-2 border-gray-200 bg-white p-6 text-center font-semibold text-gray-800 shadow-sm transition hover:border-blue-500 hover:bg-blue-50 hover:text-blue-700"
          >
            {sport.name}
          </Link>
        ))}
      </div>
    </div>
  )
}
