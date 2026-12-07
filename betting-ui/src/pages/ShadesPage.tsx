'use strict'

import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { bettingApi } from '@/api/bettingApi'
import { useAuthStore } from '@/stores/authStore'
import { ShadePeriodEditor } from '@/components/ShadePeriodEditor'

/** Agent roles whose own agent id the page starts from (staff pick the agent). */
const SHADING_AGENT_ROLES = new Set(['MasterAgent', 'Agent'])

/**
 * Line shades (legacy agent "manage lines", AgICPositionManageLines.asp): an agent moves the lines
 * its customers, and those of the agents below it, are offered. Lines managers shade any agent.
 */
export function ShadesPage(): React.ReactElement {
  const { roles, agentId: ownAgentId } = useAuthStore()
  const isAgent = roles.some((r) => SHADING_AGENT_ROLES.has(r))
  const [agentText, setAgentText] = useState(() => (isAgent && ownAgentId ? String(ownAgentId) : ''))
  const [sportTypeId, setSportTypeId] = useState<number | null>(null)
  const [gameId, setGameId] = useState<number | null>(null)

  const agentId = /^[1-9]\d{0,8}$/.test(agentText.trim()) ? Number(agentText.trim()) : null

  const sports = useQuery({ queryKey: ['sports'], queryFn: bettingApi.getSportTypes })
  // Only games still to start can be shaded usefully: ask for those, not every game of the sport.
  const [since] = useState(() => new Date().toISOString())
  const games = useQuery({
    queryKey: ['shade-games', sportTypeId, since],
    queryFn: () => bettingApi.getGames({ sportTypeId: sportTypeId ?? undefined, dateFrom: since, pageSize: 100 }),
    enabled: sportTypeId !== null,
  })
  const game = useQuery({
    queryKey: ['game', gameId],
    queryFn: () => bettingApi.getGame(gameId ?? 0),
    enabled: gameId !== null,
  })
  const upcoming = (games.data?.items ?? []).filter((g) => g.status === 'Upcoming')

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-2xl font-bold text-gray-900">Line Shades</h1>
        <p className="mt-1 text-sm text-gray-500">
          Move the lines an agent&apos;s customers are offered. An agent without a shade of its own gets the
          nearest one above it. {isAgent ? 'You can shade your own agent and the agents below it.' : ''}
        </p>
      </div>

      <div className="flex flex-wrap items-end gap-4 rounded-lg border border-gray-200 bg-white p-4">
        <label className="text-sm text-gray-700">
          Agent ID
          <input
            type="text"
            inputMode="numeric"
            value={agentText}
            onChange={(e) => setAgentText(e.target.value)}
            className="mt-1 block w-32 rounded-md border-gray-300 text-sm shadow-sm"
          />
        </label>
        <label className="text-sm text-gray-700">
          Sport
          <select
            value={sportTypeId ?? ''}
            onChange={(e) => {
              setSportTypeId(e.target.value ? Number(e.target.value) : null)
              setGameId(null)
            }}
            className="mt-1 block w-48 rounded-md border-gray-300 text-sm shadow-sm"
          >
            <option value="">Pick a sport</option>
            {sports.data?.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
          </select>
        </label>
        <label className="text-sm text-gray-700">
          Game
          <select
            value={gameId ?? ''}
            onChange={(e) => setGameId(e.target.value ? Number(e.target.value) : null)}
            disabled={sportTypeId === null}
            className="mt-1 block w-72 rounded-md border-gray-300 text-sm shadow-sm"
          >
            <option value="">{sportTypeId === null ? 'Pick a sport first' : upcoming.length === 0 && !games.isLoading ? 'No upcoming games' : 'Pick a game'}</option>
            {upcoming.map((g) => (
              <option key={g.id} value={g.id}>{g.awayTeam} @ {g.homeTeam}</option>
            ))}
          </select>
        </label>
      </div>

      {agentId === null && <p className="text-sm text-gray-500">Enter the agent to shade.</p>}
      {agentId !== null && game.data && (
        <div className="space-y-4">
          {game.data.periods.map((period) => (
            <ShadePeriodEditor key={`${period.id}-${agentId}`} period={period} agentId={agentId} />
          ))}
        </div>
      )}
    </div>
  )
}
