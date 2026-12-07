import { useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { bettingApi } from '@/api/bettingApi'
import type { Game, GradeGameResponse, PeriodScore } from '@/types/betting'
import { gradeErrorMessage, toPeriodScores, type PeriodEntry } from '@/lib/gradeGame'

/**
 * Grades a game from its period scores (Admin and LinesManager; the legacy LinesManager "Grade"
 * action). Every period with pending wagers needs a score or "no action"; grading settles the
 * wagers and finishes the game.
 */
export function GradeGamePanel({ game, onGraded }: { game: Game; onGraded: () => void }): React.ReactElement {
  const [entries, setEntries] = useState<Record<number, PeriodEntry>>(() =>
    Object.fromEntries(game.periods.map(p => [p.id, { home: '', away: '', noAction: false }])))
  const [confirming, setConfirming] = useState(false)
  const [validation, setValidation] = useState<string | null>(null)
  const [result, setResult] = useState<GradeGameResponse | null>(null)

  const grade = useMutation({
    mutationFn: (scores: PeriodScore[]) => bettingApi.gradeGame(game.id, { periodScores: scores }),
    onSuccess: (response) => {
      setResult(response)
      setConfirming(false)
      onGraded()
    },
    onError: () => setConfirming(false),
  })

  const update = (periodId: number, change: Partial<PeriodEntry>): void => {
    setEntries(prev => ({ ...prev, [periodId]: { ...prev[periodId], ...change } }))
    setValidation(null)
    setConfirming(false)
  }

  const onSubmit = (e: React.FormEvent): void => {
    e.preventDefault()
    const scores = toPeriodScores(entries)
    if (typeof scores === 'string') {
      setValidation(scores)
      return
    }
    if (!confirming) {
      setConfirming(true)
      return
    }
    grade.mutate(scores)
  }

  if (result) {
    return (
      <div role="status" className="bg-green-50 border border-green-200 rounded-lg p-5 text-sm text-green-800">
        Graded: {result.wagersGraded} wagers — {result.wagersWon} won, {result.wagersLost} lost, {result.wagersPushed} pushed,{' '}
        {result.wagersNoAction} no action; ${result.totalPayout.toFixed(2)} paid.
        {result.ledgerSettlementFailures > 0 && (
          <span className="block mt-1 text-amber-700">
            {result.ledgerSettlementFailures} settlement(s) were not accepted by accounts-service; they are retried.
          </span>
        )}
      </div>
    )
  }

  return (
    <form onSubmit={onSubmit} className="bg-white rounded-lg shadow-sm border p-5 space-y-4" aria-label="Grade game">
      <h2 className="text-lg font-semibold text-gray-800">Grade Game</h2>
      <p className="text-sm text-gray-500">
        Enter each period's final score, or mark it no action (not played). Grading settles every wager on the game.
      </p>
      {game.periods.map(period => {
        const entry = entries[period.id]
        return (
          <fieldset key={period.id} className="flex flex-wrap items-end gap-3">
            <legend className="text-sm font-medium text-gray-700 w-full">{period.periodDescription}</legend>
            <label className="text-xs text-gray-600">
              {game.awayTeam}
              <input aria-label={`${period.periodDescription} ${game.awayTeam} score`} inputMode="numeric"
                value={entry.away} disabled={entry.noAction}
                onChange={e => update(period.id, { away: e.target.value })}
                className="block w-20 border rounded px-2 py-1 text-sm" />
            </label>
            <label className="text-xs text-gray-600">
              {game.homeTeam}
              <input aria-label={`${period.periodDescription} ${game.homeTeam} score`} inputMode="numeric"
                value={entry.home} disabled={entry.noAction}
                onChange={e => update(period.id, { home: e.target.value })}
                className="block w-20 border rounded px-2 py-1 text-sm" />
            </label>
            <label className="flex items-center gap-1 text-xs text-gray-600">
              <input type="checkbox" checked={entry.noAction}
                onChange={e => update(period.id, { noAction: e.target.checked, home: '', away: '' })} />
              No action
            </label>
          </fieldset>
        )
      })}
      {validation && <p className="text-sm text-red-600">{validation}</p>}
      {grade.isError && <p className="text-sm text-red-600">{gradeErrorMessage(grade.error)}</p>}
      <button type="submit" disabled={grade.isPending}
        className={`px-4 py-2 rounded-md text-sm text-white disabled:opacity-50 ${confirming ? 'bg-red-600 hover:bg-red-700' : 'bg-indigo-600 hover:bg-indigo-700'}`}>
        {grade.isPending ? 'Grading…' : confirming ? 'Confirm: grade and settle all wagers' : 'Grade game'}
      </button>
    </form>
  )
}
