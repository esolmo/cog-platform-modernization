import { useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { format, parseISO } from 'date-fns';
import { getPosition, getSports } from '../../api/bettingApi';
import { apiErrorMessage } from '../../lib/apiError';
import { useAgentNames } from '../../lib/useAgentNames';
import { useAuthStore } from '../../stores/authStore';
import AgentSelect from '../../components/AgentSelect';
import type { GamePosition, MarketPosition, SidePosition, WagerItemType } from '../../types/reports';

const money = (n: number) => n.toLocaleString('en-US', { style: 'currency', currency: 'USD' });

/** How often the board refreshes itself while it is open. */
export const REFRESH_MS = 60_000;

const MARKET_NAMES: Record<WagerItemType, string> = {
  Spread: 'Spread', MoneyLine: 'Money line', Total: 'Total', TeamTotal: 'Team total',
};

/** A positive id from the address, or undefined. */
function idParam(value: string | null): number | undefined {
  const parsed = Number.parseInt(value ?? '', 10);
  return Number.isInteger(parsed) && parsed > 0 ? parsed : undefined;
}

function sideName(game: GamePosition, side: SidePosition): string {
  switch (side.side) {
    case 'Away': return game.awayTeam;
    case 'Home': return game.homeTeam;
    default: return side.side;
  }
}

/** The agent's result if a side wins: green when the agent comes out ahead, red when it pays. */
function IfWins({ value }: { value: number }) {
  const colour = value > 0 ? 'text-green-700' : value < 0 ? 'text-red-600' : 'text-gray-400';
  return <span className={`font-medium ${colour}`}>{money(value)}</span>;
}

const count = (n: number) => (n === 0 ? '' : String(n));

function MarketRows({ game, market }: { game: GamePosition; market: MarketPosition }) {
  return (
    <>
      {market.sides.map((side, index) => (
        <tr key={side.side} className={index === 0 ? 'border-t border-gray-100' : ''}>
          {index === 0 && (
            <th scope="rowgroup" rowSpan={market.sides.length} className="px-4 py-2 text-left font-medium text-gray-600 align-top">
              {MARKET_NAMES[market.itemType]}
            </th>
          )}
          <th scope="row" className="px-3 py-2 text-left font-normal text-gray-900">{sideName(game, side)}</th>
          <td className="px-3 py-2 text-right">{count(side.straightCount)}</td>
          <td className="px-3 py-2 text-right">{side.straightCount === 0 ? '' : money(side.straightRisk)}</td>
          <td className="px-3 py-2 text-right">{side.straightCount === 0 ? '' : money(side.straightToWin)}</td>
          <td className="px-3 py-2 text-right"><IfWins value={side.agentIfWins} /></td>
          <td className="px-3 py-2 text-right text-gray-600">{count(side.parlayLegs)}</td>
          <td className="px-3 py-2 text-right text-gray-600">{count(side.teaserLegs)}</td>
          <td className="px-3 py-2 text-right text-gray-600">{count(side.ifBetLegs)}</td>
        </tr>
      ))}
    </>
  );
}

function GameCard({ game }: { game: GamePosition }) {
  const title = `${game.awayTeam} @ ${game.homeTeam}`;
  return (
    <section aria-label={title} className="bg-white rounded-xl border border-gray-200 overflow-hidden">
      <header className="flex flex-wrap items-baseline justify-between gap-2 px-4 py-3 bg-gray-50 border-b border-gray-200">
        <h2 className="font-semibold text-gray-900">
          {game.rotationNumber && <span className="text-gray-500 mr-2">#{game.rotationNumber}</span>}
          {title}
        </h2>
        <p className="text-sm text-gray-500">
          {game.sportName} · {format(parseISO(game.gameDate), 'EEE MMM d, h:mm a')}
          {game.status !== 'Upcoming' && <span className="ml-2 rounded bg-amber-100 px-2 py-0.5 text-xs text-amber-800">{game.status}</span>}
        </p>
      </header>
      <div className="overflow-x-auto">
        {game.periods.map((period) => (
          <table key={period.periodId} className="min-w-full text-sm" aria-label={`${title}, ${period.description}`}>
            <caption className="px-4 pt-3 text-left text-xs font-semibold uppercase tracking-wide text-gray-500">{period.description}</caption>
            <thead className="text-xs text-gray-500">
              <tr>
                <th scope="col" className="px-4 py-2 text-left font-medium">Market</th>
                <th scope="col" className="px-3 py-2 text-left font-medium">Side</th>
                <th scope="col" className="px-3 py-2 text-right font-medium">Bets</th>
                <th scope="col" className="px-3 py-2 text-right font-medium">Risk</th>
                <th scope="col" className="px-3 py-2 text-right font-medium">To win</th>
                <th scope="col" className="px-3 py-2 text-right font-medium">Agent if wins</th>
                <th scope="col" className="px-3 py-2 text-right font-medium">Parlays</th>
                <th scope="col" className="px-3 py-2 text-right font-medium">Teasers</th>
                <th scope="col" className="px-3 py-2 text-right font-medium">If-bets</th>
              </tr>
            </thead>
            <tbody>
              {period.markets.map((market) => <MarketRows key={market.itemType} game={game} market={market} />)}
            </tbody>
          </table>
        ))}
      </div>
    </section>
  );
}

/**
 * Position by Game (legacy Agent Position, AgICPositionNew.asp): every game the agent's players
 * have open bets on, with each side's straight bets, what the agent wins or loses if that side
 * wins, and how many parlay, teaser and if-bet legs ride on it. Refreshes every minute.
 */
export default function PositionByGamePage() {
  const ownAgentId = useAuthStore((s) => s.agentId);
  const [params, setParams] = useSearchParams();
  const agentFilter = idParam(params.get('agent'));
  const sportFilter = idParam(params.get('sport'));

  const position = useQuery({
    queryKey: ['position', agentFilter ?? null, sportFilter ?? null],
    queryFn: () => getPosition({ agentId: agentFilter, sportTypeId: sportFilter }),
    refetchInterval: REFRESH_MS,
  });
  const sports = useQuery({ queryKey: ['sports'], queryFn: getSports, staleTime: 10 * 60_000 });
  const names = useAgentNames(ownAgentId);
  const agentChoices = useMemo(() => (names.data ? [...names.data.entries()] : []), [names.data]);

  const setParam = (key: string, value: number | null) => {
    const next = new URLSearchParams(params);
    if (value === null) next.delete(key); else next.set(key, String(value));
    setParams(next);
  };

  const report = position.data;
  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold text-gray-900">Position by Game</h1>
          <p className="text-sm text-gray-500 mt-0.5">
            Open bets on each game. "Agent if wins" is what the straight bets make or cost you if that side wins.
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <AgentSelect agents={agentChoices} value={agentFilter ?? null} onChange={(id) => setParam('agent', id)} allAgents={ownAgentId === null} />
          <select
            aria-label="Sport"
            value={sportFilter ?? ''}
            onChange={(e) => setParam('sport', e.target.value === '' ? null : Number(e.target.value))}
            className="rounded-lg border border-gray-300 bg-white px-3 py-2 text-sm"
          >
            <option value="">All sports</option>
            {(sports.data ?? []).map((sport) => <option key={sport.id} value={sport.id}>{sport.name}</option>)}
          </select>
          <button
            type="button"
            onClick={() => void position.refetch()}
            disabled={position.isFetching}
            className="px-3 py-2 text-sm bg-white border border-gray-300 rounded-lg hover:bg-gray-50 disabled:opacity-50"
          >
            {position.isFetching ? 'Refreshing…' : 'Refresh'}
          </button>
        </div>
      </div>

      {position.isError && (
        <div role="alert" className="rounded-lg border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-700">
          {apiErrorMessage(position.error, 'Could not load the position.')}
        </div>
      )}

      {report && (
        <div className="grid grid-cols-1 sm:grid-cols-3 gap-4">
          <div className="bg-white rounded-xl border border-gray-200 p-4">
            <p className="text-xs text-gray-500">Games</p>
            <p className="text-xl font-semibold text-gray-900" data-testid="games-count">{report.games.length}</p>
          </div>
          <div className="bg-white rounded-xl border border-gray-200 p-4">
            <p className="text-xs text-gray-500">Open bets</p>
            <p className="text-xl font-semibold text-gray-900" data-testid="open-bets">{report.openBets}</p>
          </div>
          <div className="bg-white rounded-xl border border-gray-200 p-4">
            <p className="text-xs text-gray-500">At risk</p>
            <p className="text-xl font-semibold text-gray-900" data-testid="total-risk">{money(report.totalRisk)}</p>
          </div>
        </div>
      )}

      {position.isPending && <p className="text-sm text-gray-500">Loading the position…</p>}
      {report && report.games.length === 0 && (
        <p className="rounded-xl border border-gray-200 bg-white px-4 py-8 text-center text-sm text-gray-500">No open bets.</p>
      )}
      {report?.games.map((game) => <GameCard key={game.gameId} game={game} />)}
    </div>
  );
}
