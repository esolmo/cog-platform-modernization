import { useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { format, parseISO } from 'date-fns';
import { getWeeklyFigures } from '../../api/bettingApi';
import { getAgentHierarchy, listAgents } from '../../api/accountsApi';
import { apiErrorMessage } from '../../lib/apiError';
import { userTimeZone, weekAt, weekLabel } from '../../lib/weeks';
import { useAuthStore } from '../../stores/authStore';
import type { AgentHierarchyNode } from '../../types/accounts';
import type { PlayerFigures } from '../../types/reports';
import DayWagers from './DayWagers';

const money = (n: number) => n.toLocaleString('en-US', { style: 'currency', currency: 'USD' });

/** A result as the legacy grid shows it: green when the player won, red when it lost, blank when nothing was graded. */
function Figure({ value, strong = false }: { value: number; strong?: boolean }) {
  const colour = value > 0 ? 'text-green-700' : value < 0 ? 'text-red-600' : 'text-gray-400';
  return <span className={`${colour} ${strong ? 'font-semibold' : ''}`}>{value === 0 ? '0' : money(value)}</span>;
}

function flatten(node: AgentHierarchyNode, into = new Map<number, string>()): Map<number, string> {
  into.set(node.id, node.loginName);
  node.children.forEach((child) => flatten(child, into));
  return into;
}

/** The agents' login names, for the group headings: an agent's own tree, or every agent for staff. */
function useAgentNames(ownAgentId: number | null) {
  return useQuery({
    queryKey: ['agent-names', ownAgentId],
    queryFn: async () => (ownAgentId === null
      ? new Map((await listAgents()).map((agent) => [agent.id, agent.loginName]))
      : flatten(await getAgentHierarchy(ownAgentId))),
    staleTime: 5 * 60_000,
  });
}

interface DayPick { player: PlayerFigures; day: string }

/**
 * Weekly Figures (legacy AgICCustDailyFigure.asp): what each player won or lost on each day of
 * a Monday-to-Sunday week, by when the bets were graded, grouped by agent, with what their open
 * bets risk. Days are the user's own. Picking a day lists the bets behind it.
 */
export default function WeeklyFiguresPage() {
  const ownAgentId = useAuthStore((s) => s.agentId);
  const [params, setParams] = useSearchParams();
  const offset = Math.min(0, Number.parseInt(params.get('week') ?? '0', 10) || 0);
  // An agent id from the address; anything else there means every agent.
  const parsedAgent = Number.parseInt(params.get('agent') ?? '', 10);
  const agentFilter = Number.isInteger(parsedAgent) && parsedAgent > 0 ? parsedAgent : undefined;
  const agentParam = agentFilter === undefined ? null : String(agentFilter);
  const week = useMemo(() => weekAt(offset), [offset]);
  const timeZone = userTimeZone();
  const [picked, setPicked] = useState<DayPick | null>(null);

  const figures = useQuery({
    queryKey: ['weekly-figures', week.start.toISOString(), timeZone, agentFilter ?? null],
    queryFn: () => getWeeklyFigures({ from: week.start, to: week.end, timeZone, agentId: agentFilter }),
  });
  const names = useAgentNames(ownAgentId);
  const agentName = (id: number) => names.data?.get(id) ?? `Agent #${id}`;

  const setParam = (key: string, value: string | null) => {
    const next = new URLSearchParams(params);
    if (value === null) next.delete(key); else next.set(key, value);
    setParams(next);
    setPicked(null);
  };

  const report = figures.data;
  const groups = useMemo(() => {
    const byAgent = new Map<number, PlayerFigures[]>();
    report?.players.forEach((p) => byAgent.set(p.agentId, [...(byAgent.get(p.agentId) ?? []), p]));
    return [...byAgent.entries()];
  }, [report]);
  const agentChoices = names.data ? [...names.data.entries()] : [];

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold text-gray-900">Weekly Figures</h1>
          <p className="text-sm text-gray-500 mt-0.5">
            What each player won or lost, by the day the bets were graded. Positive: the player won.
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          {agentChoices.length > 1 && (
            <label className="text-sm text-gray-600">
              <span className="sr-only">Agent</span>
              <select
                aria-label="Agent"
                value={agentParam ?? ''}
                onChange={(e) => setParam('agent', e.target.value === '' ? null : e.target.value)}
                className="rounded-lg border border-gray-300 bg-white px-3 py-2 text-sm"
              >
                <option value="">{ownAgentId === null ? 'All agents' : 'All my agents'}</option>
                {agentChoices.map(([id, login]) => <option key={id} value={id}>{login}</option>)}
              </select>
            </label>
          )}
          <div role="group" aria-label="Week" className="flex items-center gap-1">
            <button type="button" onClick={() => setParam('week', String(offset - 1))}
              className="px-3 py-2 text-sm bg-white border border-gray-300 rounded-lg hover:bg-gray-50">
              ‹ Previous
            </button>
            <span className="px-3 text-sm font-medium text-gray-800" data-testid="week-label">{weekLabel(week)}</span>
            <button type="button" onClick={() => setParam('week', offset + 1 >= 0 ? null : String(offset + 1))} disabled={offset === 0}
              className="px-3 py-2 text-sm bg-white border border-gray-300 rounded-lg hover:bg-gray-50 disabled:opacity-40">
              Next ›
            </button>
            {offset !== 0 && (
              <button type="button" onClick={() => setParam('week', null)}
                className="px-3 py-2 text-sm text-indigo-700 hover:underline">
                This week
              </button>
            )}
          </div>
        </div>
      </div>

      {report && (
        <div className="grid grid-cols-2 md:grid-cols-3 gap-4">
          {[
            { label: 'Week total (players)', node: <Figure value={report.total} strong /> },
            { label: 'Players', node: <span className="font-semibold text-gray-800">{report.players.length}</span> },
            { label: 'Open bets risk', node: <span className="font-semibold text-gray-800">{money(report.pendingRisk)}</span> },
          ].map(({ label, node }) => (
            <div key={label} className="bg-white rounded-lg shadow p-4">
              <p className="text-xs text-gray-500 mb-1">{label}</p>
              <p className="text-xl" data-testid={`summary-${label}`}>{node}</p>
            </div>
          ))}
        </div>
      )}

      {figures.isLoading && <p className="text-sm text-gray-500">Loading…</p>}
      {figures.isError && (
        <p role="alert" className="text-sm text-red-600">
          {apiErrorMessage(figures.error, 'Could not load the weekly figures.')}
        </p>
      )}
      {report && report.players.length === 0 && (
        <p className="text-sm text-gray-500 text-center py-12">No bets were graded this week, and none are open.</p>
      )}

      {report && report.players.length > 0 && (
        <div className="bg-white rounded-xl shadow-sm border border-gray-200 overflow-x-auto">
          <table className="w-full text-sm">
            <thead className="bg-gray-50 border-b border-gray-200 text-xs font-semibold text-gray-500 uppercase tracking-wide">
              <tr>
                <th scope="col" className="px-4 py-3 text-left">Player</th>
                {report.days.map((day) => (
                  <th key={day} scope="col" className="px-3 py-3 text-right">
                    <div>{format(parseISO(day), 'EEE')}</div>
                    <div className="font-normal normal-case">{format(parseISO(day), 'M/d')}</div>
                  </th>
                ))}
                <th scope="col" className="px-4 py-3 text-right">Week</th>
                <th scope="col" className="px-4 py-3 text-right">Open bets</th>
              </tr>
            </thead>
            {groups.map(([agentId, players]) => (
              <tbody key={agentId} className="divide-y divide-gray-100" aria-label={agentName(agentId)}>
                <tr className="bg-gray-100">
                  <th scope="rowgroup" colSpan={report.days.length + 3} className="px-4 py-2 text-left text-xs font-semibold text-gray-700">
                    {agentName(agentId)}
                  </th>
                </tr>
                {players.map((player) => (
                  <tr key={player.customerId} data-testid="player-row">
                    <th scope="row" className="px-4 py-2 text-left font-medium text-gray-900">{player.loginName}</th>
                    {player.days.map((value, index) => {
                      const day = report.days[index]!;
                      const isPicked = picked?.player.customerId === player.customerId && picked.day === day;
                      return (
                        <td key={day} className="px-1 py-1 text-right">
                          <button
                            type="button"
                            aria-label={`${player.loginName} ${format(parseISO(day), 'EEEE')}: ${money(value)}`}
                            aria-pressed={isPicked}
                            onClick={() => setPicked(isPicked ? null : { player, day })}
                            className={`w-full rounded px-2 py-1 text-right hover:bg-indigo-50 ${isPicked ? 'ring-2 ring-indigo-500' : ''}`}
                          >
                            <Figure value={value} />
                          </button>
                        </td>
                      );
                    })}
                    <td className="px-4 py-2 text-right"><Figure value={player.total} strong /></td>
                    <td className="px-4 py-2 text-right text-gray-700">
                      {player.pendingCount === 0 ? '' : `${money(player.pendingRisk)} (${player.pendingCount})`}
                    </td>
                  </tr>
                ))}
                {groups.length > 1 && (
                  <tr className="bg-gray-50 text-xs" data-testid="agent-subtotal">
                    <th scope="row" className="px-4 py-2 text-left font-semibold text-gray-600">{agentName(agentId)} total</th>
                    {report.days.map((day, index) => (
                      <td key={day} className="px-3 py-2 text-right">
                        <Figure value={players.reduce((sum, p) => sum + (p.days[index] ?? 0), 0)} />
                      </td>
                    ))}
                    <td className="px-4 py-2 text-right"><Figure value={players.reduce((sum, p) => sum + p.total, 0)} strong /></td>
                    <td className="px-4 py-2 text-right text-gray-600">{money(players.reduce((sum, p) => sum + p.pendingRisk, 0))}</td>
                  </tr>
                )}
              </tbody>
            ))}
            <tfoot className="bg-gray-50 border-t border-gray-200 font-semibold">
              <tr data-testid="totals-row">
                <th scope="row" className="px-4 py-3 text-left">Total</th>
                {report.dayTotals.map((value, index) => (
                  <td key={report.days[index]} className="px-3 py-3 text-right"><Figure value={value} strong /></td>
                ))}
                <td className="px-4 py-3 text-right"><Figure value={report.total} strong /></td>
                <td className="px-4 py-3 text-right text-gray-700">{money(report.pendingRisk)}</td>
              </tr>
            </tfoot>
          </table>
        </div>
      )}

      {picked && (
        <DayWagers
          customerId={picked.player.customerId}
          loginName={picked.player.loginName}
          day={picked.day}
          onClose={() => setPicked(null)}
        />
      )}
    </div>
  );
}
