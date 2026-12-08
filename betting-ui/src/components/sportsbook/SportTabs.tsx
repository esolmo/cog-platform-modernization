'use strict'

import { useQuery } from '@tanstack/react-query'
import { NavLink } from 'react-router-dom'
import { bettingApi } from '@/api/bettingApi'

/** The sports open for betting, as tabs over the board. */
export function SportTabs(): React.ReactElement | null {
  const { data: sports } = useQuery({ queryKey: ['sports'], queryFn: bettingApi.getSportTypes, staleTime: 5 * 60_000 })
  if (!sports?.length) return null

  return (
    <nav aria-label="Sports" className="bg-slate-800">
      <div className="mx-auto flex max-w-7xl gap-1 overflow-x-auto px-4">
        {sports.map((sport) => (
          <NavLink
            key={sport.id}
            to={`/sports/${sport.id}/games`}
            className={({ isActive }) =>
              `whitespace-nowrap border-b-2 px-4 py-3 text-sm font-semibold transition-colors ${
                isActive ? 'border-emerald-400 text-white' : 'border-transparent text-slate-300 hover:text-white'
              }`
            }
          >
            {sport.name}
          </NavLink>
        ))}
      </div>
    </nav>
  )
}
