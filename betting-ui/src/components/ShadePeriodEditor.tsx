'use strict'

import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { bettingApi } from '@/api/bettingApi'
import { describeLines, shadeErrorMessage, toShadeEntry, toShadeRequest, type ShadeEntry } from '@/lib/shades'
import type { GamePeriod, LineShade } from '@/types/betting'

interface Props {
  period: GamePeriod
  agentId: number
}

const FIELDS: { key: keyof ShadeEntry; label: string; hint: string }[] = [
  { key: 'spread', label: 'Spread', hint: 'points, ±0.5' },
  { key: 'homeMoneyLine', label: 'Home ML', hint: 'cents' },
  { key: 'awayMoneyLine', label: 'Away ML', hint: 'cents' },
  { key: 'total', label: 'Total', hint: 'points, ±0.5' },
]

/** One period: the posted lines, what the agent's customers are offered, and the agent's own shade. */
export function ShadePeriodEditor({ period, agentId }: Props): React.ReactElement {
  const shade = useQuery({
    queryKey: ['shade', period.id, agentId],
    queryFn: () => bettingApi.getShade(period.id, agentId),
    retry: false,
  })
  if (shade.isLoading) return <p className="text-sm text-gray-500">Loading {period.periodDescription}…</p>
  // Remounted per loaded shade, so the form starts from it.
  return <ShadeForm key={JSON.stringify(shade.data ?? null)} period={period} agentId={agentId} saved={shade.data ?? null} loadError={shade.error} />
}

function ShadeForm({ period, agentId, saved, loadError }: Props & { saved: LineShade | null; loadError: unknown }): React.ReactElement {
  const queryClient = useQueryClient()
  const [entry, setEntry] = useState<ShadeEntry>(() => toShadeEntry(saved))
  const [message, setMessage] = useState<string | null>(null)

  const offered = useQuery({
    queryKey: ['agent-lines', period.id, agentId],
    queryFn: () => bettingApi.getAgentLines(period.id, agentId),
    retry: false,
  })

  const refresh = async (): Promise<void> => {
    await queryClient.invalidateQueries({ queryKey: ['shade', period.id, agentId] })
    await queryClient.invalidateQueries({ queryKey: ['agent-lines', period.id, agentId] })
  }

  const save = useMutation({
    mutationFn: (request: LineShade) => bettingApi.applyShade(period.id, request),
    onSuccess: refresh,
    onError: (error) => setMessage(shadeErrorMessage(error)),
  })
  const remove = useMutation({
    mutationFn: () => bettingApi.removeShade(period.id, agentId),
    onSuccess: refresh,
    onError: (error) => setMessage(shadeErrorMessage(error)),
  })

  const onSubmit = (event: React.FormEvent): void => {
    event.preventDefault()
    const request = toShadeRequest(agentId, entry)
    if (typeof request === 'string') {
      setMessage(request)
      return
    }
    setMessage(null)
    save.mutate(request)
  }

  const busy = save.isPending || remove.isPending
  return (
    <form onSubmit={onSubmit} aria-label={`Shade ${period.periodDescription}`} className="rounded-lg border border-gray-200 bg-white p-4 space-y-3">
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <h3 className="font-semibold text-gray-900">{period.periodDescription}</h3>
        <span className="text-xs text-gray-500">{saved ? 'Own shade' : 'No shade of its own (inherits the nearest agent above)'}</span>
      </div>
      <dl className="grid grid-cols-1 gap-1 text-sm sm:grid-cols-2">
        <div><dt className="inline text-gray-500">Posted: </dt><dd className="inline">{describeLines(period.lines)}</dd></div>
        <div>
          <dt className="inline text-gray-500">Offered to agent #{agentId}: </dt>
          <dd className="inline" data-testid={`offered-${period.id}`}>
            {offered.isError ? shadeErrorMessage(offered.error) : describeLines(offered.data)}
          </dd>
        </div>
      </dl>
      <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
        {FIELDS.map(({ key, label, hint }) => (
          <label key={key} className="text-xs text-gray-600">
            {label} <span className="text-gray-400">({hint})</span>
            <input
              type="text"
              inputMode="decimal"
              value={entry[key]}
              onChange={(e) => setEntry({ ...entry, [key]: e.target.value })}
              aria-label={`${period.periodDescription} ${label}`}
              className="mt-1 block w-full rounded-md border-gray-300 text-sm shadow-sm"
            />
          </label>
        ))}
      </div>
      {(message ?? (loadError ? shadeErrorMessage(loadError) : null)) && (
        <p role="alert" className="text-sm text-red-600">{message ?? shadeErrorMessage(loadError)}</p>
      )}
      <div className="flex gap-2">
        <button type="submit" disabled={busy} className="rounded-md bg-indigo-600 px-4 py-1.5 text-sm font-semibold text-white hover:bg-indigo-700 disabled:opacity-50">
          Save shade
        </button>
        {saved && (
          <button type="button" disabled={busy} onClick={() => remove.mutate()} className="rounded-md border border-gray-300 px-4 py-1.5 text-sm text-gray-700 hover:bg-gray-50 disabled:opacity-50">
            Remove shade
          </button>
        )}
      </div>
    </form>
  )
}
