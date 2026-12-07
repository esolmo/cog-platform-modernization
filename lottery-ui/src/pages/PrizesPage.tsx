import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { isAxiosError } from 'axios';
import { GamePrizes, lotteryApi } from '../api/lottery';
import { AccountMenu } from '../components/AccountMenu';
import { formatMultiplier, prizeMultiplierError } from '../lib/prizes';

function apiError(err: unknown): string {
  if (isAxiosError<{ error?: string }>(err) && err.response?.data?.error) return err.response.data.error;
  return 'The request failed; please retry.';
}

/** Admin and LotteryManager: what each game pays per unit staked. */
export default function PrizesPage() {
  const { data: games, isLoading, error } = useQuery({ queryKey: ['lottery-prizes'], queryFn: lotteryApi.getPrizes });

  return (
    <div className="min-h-screen bg-gray-50">
      <header className="bg-indigo-700 text-white px-8 py-4 flex items-center justify-between">
        <div className="flex items-center gap-4">
          <Link to="/games" className="text-indigo-200 hover:text-white">&larr; Games</Link>
          <h1 className="text-2xl font-bold">Game Prizes</h1>
        </div>
        <AccountMenu />
      </header>

      <main className="max-w-3xl mx-auto p-8 space-y-4">
        <p className="text-sm text-gray-600">
          A winner is paid the multiplier times the amount staked. A boxed pick&apos;s amount is split over its
          permutations, and the winning one pays the boxed multiplier times its share. Tickets already sold keep the
          prize they were bought with.
        </p>
        {isLoading && <p className="text-gray-500">Loading games...</p>}
        {error && <p className="text-red-600">{apiError(error)}</p>}
        {games?.map((game) => <GamePrizesForm key={game.id} game={game} />)}
      </main>
    </div>
  );
}

function GamePrizesForm({ game }: { game: GamePrizes }) {
  const queryClient = useQueryClient();
  const [straight, setStraight] = useState(String(game.straightPrizeMultiplier));
  const [boxed, setBoxed] = useState(String(game.boxedPrizeMultiplier));
  const [saved, setSaved] = useState<string | null>(null);

  const save = useMutation({
    mutationFn: () => lotteryApi.updatePrizes(game.id, Number(straight), Number(boxed)),
    onSuccess: (updated) => {
      setSaved(`Saved: straight pays ${formatMultiplier(updated.straightPrizeMultiplier)}, boxed ${formatMultiplier(updated.boxedPrizeMultiplier)}.`);
      void queryClient.invalidateQueries({ queryKey: ['lottery-prizes'] });
      void queryClient.invalidateQueries({ queryKey: ['lottery-games'] });
    },
  });

  const validation = prizeMultiplierError(straight, 'Straight') ?? prizeMultiplierError(boxed, 'Boxed');
  const unchanged = Number(straight) === game.straightPrizeMultiplier && Number(boxed) === game.boxedPrizeMultiplier;

  return (
    <section data-testid={`prizes-${game.id}`} className="bg-white rounded-lg border border-gray-200 p-5">
      <div className="flex items-start justify-between gap-4">
        <div>
          <h2 className="font-semibold text-gray-900">{game.name}{game.isActive ? '' : ' (inactive)'}</h2>
          <p className="text-xs text-gray-500">
            {game.prizesUpdatedAt
              ? `Changed by ${game.prizesUpdatedBy ?? 'unknown'} at ${new Date(game.prizesUpdatedAt).toLocaleString()}`
              : 'Default prizes'}
          </p>
        </div>
      </div>

      <form
        className="mt-3 flex flex-wrap items-end gap-4"
        onSubmit={(e) => {
          e.preventDefault();
          setSaved(null);
          if (!validation) save.mutate();
        }}
      >
        <label className="text-sm text-gray-700">
          Straight pays (×)
          <input value={straight} onChange={(e) => setStraight(e.target.value)} inputMode="decimal"
            className="mt-1 block w-32 rounded border border-gray-300 px-2 py-1" />
        </label>
        <label className="text-sm text-gray-700">
          Boxed pays (×)
          <input value={boxed} onChange={(e) => setBoxed(e.target.value)} inputMode="decimal"
            className="mt-1 block w-32 rounded border border-gray-300 px-2 py-1" />
        </label>
        <button type="submit" disabled={!!validation || unchanged || save.isPending}
          className="rounded bg-indigo-600 px-3 py-1.5 text-sm text-white hover:bg-indigo-700 disabled:opacity-50">
          {save.isPending ? 'Saving…' : 'Save prizes'}
        </button>
      </form>
      {validation && <p className="mt-2 text-sm text-red-600">{validation}</p>}
      {save.isError && <p className="mt-2 text-sm text-red-600">{apiError(save.error)}</p>}
      {saved && <p role="status" className="mt-2 text-sm text-green-700">{saved}</p>}
    </section>
  );
}
