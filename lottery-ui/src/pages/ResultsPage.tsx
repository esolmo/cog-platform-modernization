import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { isAxiosError } from 'axios';
import { lotteryApi, type DrawingResult, type GradingSummary } from '../api/lottery';
import { AccountMenu } from '../components/AccountMenu';
import { useAuthStore } from '../stores/authStore';

const LOOK_BACK_OPTIONS = [1, 7, 31] as const;

/** The digits a result for this game must have. */
function digitCount(gameType: DrawingResult['gameType']): number {
  return gameType === 'Pick4' ? 4 : 3;
}

function apiError(err: unknown): string {
  if (isAxiosError<{ error?: string }>(err) && err.response?.data?.error) return err.response.data.error;
  return 'The request failed; please try again.';
}

function money(amount: number): string {
  return `${amount < 0 ? '-' : ''}$${Math.abs(amount).toFixed(2)}`;
}

function summaryText(summary: GradingSummary): string {
  const parts = [
    `${summary.ticketsGraded} tickets graded, ${summary.winners} ${summary.winners === 1 ? 'winner' : 'winners'} paid ${money(summary.totalPaid)}`,
  ];
  if (summary.ticketsRegraded > 0) parts.push(`${summary.ticketsRegraded} re-graded, net ${money(summary.netAdjustment)}`);
  if (summary.ticketsAwaitingPayout > 0) parts.push(`${summary.ticketsAwaitingPayout} awaiting payout`);
  if (summary.ticketsAwaitingAdjustment > 0) parts.push(`${summary.ticketsAwaitingAdjustment} awaiting adjustment`);
  if (summary.ticketsRemaining > 0) parts.push(`${summary.ticketsRemaining} more being graded in the background`);
  const retry = summary.ticketsAwaitingPayout + summary.ticketsAwaitingAdjustment > 0 ? ' Grade again later.' : '';
  return `${parts.join('; ')}.${retry}`;
}

/**
 * Lottery managers post drawing results here. Posting grades the drawing's tickets and pays the
 * winners, and a posted result cannot be changed, so the digits are confirmed before they are sent.
 */
export default function ResultsPage() {
  const [days, setDays] = useState<(typeof LOOK_BACK_OPTIONS)[number]>(7);
  const { data: drawings, isLoading, error } = useQuery({
    queryKey: ['drawing-results', days],
    queryFn: () => lotteryApi.getRecentResults(days),
  });

  return (
    <div className="min-h-screen bg-gray-50">
      <header className="bg-indigo-700 text-white px-8 py-4 flex items-center justify-between">
        <div className="flex items-center gap-4">
          <Link to="/games" className="text-indigo-200 hover:text-white">&larr; Games</Link>
          <h1 className="text-2xl font-bold">Drawing Results</h1>
        </div>
        <AccountMenu />
      </header>

      <main className="max-w-4xl mx-auto p-8 space-y-4">
        <div className="flex items-center gap-2 text-sm">
          <label htmlFor="look-back" className="text-gray-600">Drawings held in the last</label>
          <select id="look-back" value={days} onChange={(e) => setDays(Number(e.target.value) as typeof days)}
            className="rounded border border-gray-300 px-2 py-1">
            {LOOK_BACK_OPTIONS.map((d) => <option key={d} value={d}>{d === 1 ? '24 hours' : `${d} days`}</option>)}
          </select>
        </div>

        {isLoading && <p className="text-gray-500">Loading drawings...</p>}
        {error && <p className="text-red-600">{apiError(error)}</p>}
        {drawings && drawings.length === 0 && <p className="text-gray-500">No drawings were held in this period.</p>}
        {drawings?.map((drawing) => <DrawingRow key={drawing.id} drawing={drawing} />)}
      </main>
    </div>
  );
}

function DrawingRow({ drawing }: { drawing: DrawingResult }) {
  const queryClient = useQueryClient();
  const digits = digitCount(drawing.gameType);
  const [numbers, setNumbers] = useState('');
  const [confirming, setConfirming] = useState(false);
  const [message, setMessage] = useState<{ kind: 'ok' | 'error'; text: string } | null>(null);
  const valid = new RegExp(`^[0-9]{${digits}}$`).test(numbers);

  const onDone = (summary: GradingSummary) => {
    setMessage({ kind: 'ok', text: summaryText(summary) });
    setConfirming(false);
    void queryClient.invalidateQueries({ queryKey: ['drawing-results'] });
  };
  const onFail = (err: unknown) => {
    setMessage({ kind: 'error', text: apiError(err) });
    setConfirming(false);
  };

  const isAdmin = useAuthStore((s) => s.roles.includes('Admin'));
  const [correcting, setCorrecting] = useState(false);
  const [reason, setReason] = useState('');

  const post = useMutation({ mutationFn: () => lotteryApi.postResult(drawing.id, numbers), onSuccess: onDone, onError: onFail });
  const grade = useMutation({ mutationFn: () => lotteryApi.gradeDrawing(drawing.id), onSuccess: onDone, onError: onFail });
  const correct = useMutation({
    mutationFn: () => lotteryApi.correctResult(drawing.id, numbers, reason.trim()),
    onSuccess: (summary) => {
      setCorrecting(false);
      setNumbers('');
      setReason('');
      onDone(summary);
    },
    onError: onFail,
  });
  const canCorrect = valid && numbers !== drawing.winningNumbers && reason.trim().length > 0;

  return (
    <section data-testid={`drawing-${drawing.id}`} className="bg-white rounded-lg border border-gray-200 p-5">
      <div className="flex items-start justify-between gap-4">
        <div>
          <h2 className="font-semibold text-gray-900">{drawing.gameName} · {drawing.name}</h2>
          <p className="text-sm text-gray-500">{new Date(drawing.drawingDate).toLocaleString()}</p>
          <p className="text-sm text-gray-500">
            {drawing.ticketCount} tickets{drawing.pendingTicketCount > 0 ? `, ${drawing.pendingTicketCount} pending` : ''}
          </p>
        </div>

        {drawing.winningNumbers ? (
          <div className="text-right">
            <p className="font-mono text-xl font-bold text-indigo-700" data-testid="posted-result">
              {drawing.winningNumbers.split('').join('-')}
            </p>
            <p className="text-xs text-gray-500">
              posted by {drawing.resultPostedBy ?? 'unknown'}
              {drawing.resultPostedAt ? ` at ${new Date(drawing.resultPostedAt).toLocaleString()}` : ''}
            </p>
            <div className="mt-2 flex justify-end gap-2">
              {drawing.pendingTicketCount > 0 && (
                <button type="button" onClick={() => grade.mutate()} disabled={grade.isPending}
                  className="rounded bg-amber-500 px-3 py-1 text-sm text-white hover:bg-amber-600 disabled:opacity-50">
                  {grade.isPending ? 'Grading…' : 'Grade again'}
                </button>
              )}
              {isAdmin && !correcting && (
                <button type="button" onClick={() => { setMessage(null); setCorrecting(true); }}
                  className="rounded border border-red-300 px-3 py-1 text-sm text-red-700 hover:bg-red-50">
                  Correct result
                </button>
              )}
            </div>
          </div>
        ) : confirming ? (
          <div className="text-right space-y-2" role="group" aria-label="Confirm result">
            <p className="text-sm text-gray-700">
              Post <span className="font-mono font-bold">{numbers.split('').join('-')}</span>? Winners are paid at once
              and the result cannot be changed.
            </p>
            <div className="flex justify-end gap-2">
              <button type="button" onClick={() => setConfirming(false)} disabled={post.isPending}
                className="rounded border border-gray-300 px-3 py-1 text-sm">Cancel</button>
              <button type="button" onClick={() => post.mutate()} disabled={post.isPending}
                className="rounded bg-indigo-600 px-3 py-1 text-sm text-white hover:bg-indigo-700 disabled:opacity-50">
                {post.isPending ? 'Posting…' : 'Confirm and grade'}
              </button>
            </div>
          </div>
        ) : (
          <form className="flex items-end gap-2" onSubmit={(e) => { e.preventDefault(); if (valid) { setMessage(null); setConfirming(true); } }}>
            <div>
              <label htmlFor={`numbers-${drawing.id}`} className="block text-xs text-gray-500">
                Winning numbers ({digits} digits)
              </label>
              <input id={`numbers-${drawing.id}`} inputMode="numeric" maxLength={digits} value={numbers}
                onChange={(e) => setNumbers(e.target.value.replace(/[^0-9]/g, ''))}
                className="w-24 rounded border border-gray-300 px-2 py-1 font-mono tracking-widest" />
            </div>
            <button type="submit" disabled={!valid}
              className="rounded bg-indigo-600 px-3 py-1 text-sm text-white hover:bg-indigo-700 disabled:opacity-50">
              Post result
            </button>
          </form>
        )}
      </div>

      {drawing.winningNumbers && correcting && (
        <div className="mt-4 rounded border border-red-200 bg-red-50 p-4 space-y-2" role="group" aria-label="Correct result">
          <p className="text-sm text-red-800">
            Correcting re-grades every ticket: winnings paid on {drawing.winningNumbers.split('').join('-')} are
            taken back and the new winners are paid.
          </p>
          <div className="flex flex-wrap items-end gap-2">
            <div>
              <label htmlFor={`correct-numbers-${drawing.id}`} className="block text-xs text-gray-600">
                Correct numbers ({digits} digits)
              </label>
              <input id={`correct-numbers-${drawing.id}`} inputMode="numeric" maxLength={digits} value={numbers}
                onChange={(e) => setNumbers(e.target.value.replace(/[^0-9]/g, ''))}
                className="w-24 rounded border border-gray-300 px-2 py-1 font-mono tracking-widest" />
            </div>
            <div className="flex-1">
              <label htmlFor={`correct-reason-${drawing.id}`} className="block text-xs text-gray-600">Reason</label>
              <input id={`correct-reason-${drawing.id}`} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)}
                className="w-full rounded border border-gray-300 px-2 py-1" />
            </div>
            <button type="button" onClick={() => setCorrecting(false)} disabled={correct.isPending}
              className="rounded border border-gray-300 px-3 py-1 text-sm">Cancel</button>
            <button type="button" onClick={() => correct.mutate()} disabled={!canCorrect || correct.isPending}
              className="rounded bg-red-600 px-3 py-1 text-sm text-white hover:bg-red-700 disabled:opacity-50">
              {correct.isPending ? 'Correcting…' : 'Correct and re-grade'}
            </button>
          </div>
        </div>
      )}

      {drawing.corrections.length > 0 && (
        <ul className="mt-3 space-y-1 text-xs text-gray-600" aria-label="Corrections">
          {drawing.corrections.map((c) => (
            <li key={c.resultVersion}>
              Corrected from <span className="font-mono">{c.previousNumbers}</span> to{' '}
              <span className="font-mono">{c.newNumbers}</span> by {c.correctedBy} on{' '}
              {new Date(c.correctedAt).toLocaleString()}: {c.reason}
            </li>
          ))}
        </ul>
      )}

      {message && (
        <p role={message.kind === 'error' ? 'alert' : 'status'}
          className={`mt-3 text-sm ${message.kind === 'error' ? 'text-red-600' : 'text-green-700'}`}>
          {message.text}
        </p>
      )}
    </section>
  );
}
