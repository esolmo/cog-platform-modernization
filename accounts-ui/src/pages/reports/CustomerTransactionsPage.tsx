import { useMemo } from 'react';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { format, parseISO } from 'date-fns';
import { getAgentTransactions } from '../../api/accountsApi';
import { apiErrorMessage } from '../../lib/apiError';
import { useAgentNames } from '../../lib/useAgentNames';
import { CATEGORIES, PERIODS, asPeriodKey, periodRange } from '../../lib/agentTransactions';
import { useAuthStore } from '../../stores/authStore';
import AgentSelect from '../../components/AgentSelect';
import AgentHeaderFigures from '../../components/AgentHeaderFigures';
import type { TransactionCategory } from '../../types/accounts';

const money = (n: number) => n.toLocaleString('en-US', { style: 'currency', currency: 'USD' });

export const PAGE_SIZE = 50;

function idParam(value: string | null): number | undefined {
  const parsed = Number.parseInt(value ?? '', 10);
  return Number.isInteger(parsed) && parsed > 0 ? parsed : undefined;
}

/**
 * Customer Transactions (legacy AgTransactions.asp): the deposits, withdrawals, free play and
 * adjustments of every player under an agent and its sub-agents, newest first, with the agent
 * menu's header figures on top. Filters live in the address.
 */
export default function CustomerTransactionsPage() {
  const ownAgentId = useAuthStore((s) => s.agentId);
  const [params, setParams] = useSearchParams();
  const agentFilter = idParam(params.get('agent'));
  const playerFilter = idParam(params.get('player'));
  const periodKey = asPeriodKey(params.get('period'));
  const categories = useMemo(
    () => CATEGORIES.map((c) => c.key).filter((key) => (params.get('types') ?? '').split(',').includes(key)),
    [params],
  );
  const page = Math.max(1, idParam(params.get('page')) ?? 1);
  const period = useMemo(() => periodRange(periodKey), [periodKey]);

  const names = useAgentNames(ownAgentId);
  const agentChoices = useMemo(() => (names.data ? [...names.data.entries()] : []), [names.data]);
  const agentId = agentFilter ?? ownAgentId ?? undefined;
  const agentName = agentId === undefined ? '' : names.data?.get(agentId) ?? `Agent #${agentId}`;

  const transactions = useQuery({
    queryKey: ['agent-transactions', agentId, period.start.toISOString(), playerFilter ?? null, categories.join(','), page],
    queryFn: () => getAgentTransactions(agentId!, {
      from: period.start, to: period.end, customerId: playerFilter, categories, page, pageSize: PAGE_SIZE,
    }),
    enabled: agentId !== undefined,
    placeholderData: keepPreviousData,
  });

  /** Changes the filters and goes back to the first page. */
  const update = (changes: Record<string, string | null>) => {
    const next = new URLSearchParams(params);
    Object.entries(changes).forEach(([key, value]) => (value === null ? next.delete(key) : next.set(key, value)));
    if (!('page' in changes)) next.delete('page');
    setParams(next);
  };
  const toggleCategory = (key: TransactionCategory) => {
    const chosen = categories.includes(key) ? categories.filter((c) => c !== key) : [...categories, key];
    update({ types: chosen.length === 0 ? null : chosen.join(',') });
  };

  const report = transactions.data;
  const pages = report ? Math.max(1, Math.ceil(report.totalCount / report.pageSize)) : 1;
  const playerName = playerFilter === undefined ? null
    : report?.items.find((t) => t.customerId === playerFilter)?.customerLoginName ?? `Player #${playerFilter}`;

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold text-gray-900">Customer Transactions</h1>
          <p className="text-sm text-gray-500 mt-0.5">Deposits, withdrawals, free play and adjustments of your players. Bets are not listed.</p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <AgentSelect
            agents={agentChoices}
            value={agentFilter ?? null}
            onChange={(id) => update({ agent: id === null ? null : String(id), player: null })}
            allAgents={ownAgentId === null}
            emptyLabel={ownAgentId === null ? 'Choose an agent' : undefined}
          />
          <select
            aria-label="Period"
            value={periodKey}
            onChange={(e) => update({ period: e.target.value === 'this-week' ? null : e.target.value })}
            className="rounded-lg border border-gray-300 bg-white px-3 py-2 text-sm"
          >
            {Object.entries(PERIODS).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
          </select>
        </div>
      </div>

      {agentId !== undefined && <AgentHeaderFigures agentId={agentId} agentName={agentName} />}

      <fieldset className="flex flex-wrap items-center gap-4 text-sm">
        <legend className="sr-only">Kinds of transaction</legend>
        {CATEGORIES.map(({ key, label }) => (
          <label key={key} className="flex items-center gap-1.5">
            <input type="checkbox" checked={categories.includes(key)} onChange={() => toggleCategory(key)} />
            {label}
          </label>
        ))}
        <span className="text-gray-500">{categories.length === 0 ? '(all kinds)' : ''}</span>
        {playerName && (
          <button type="button" onClick={() => update({ player: null })}
            className="rounded-full bg-indigo-50 px-3 py-1 text-indigo-700 hover:bg-indigo-100">
            Player: {playerName} ✕
          </button>
        )}
      </fieldset>

      {agentId === undefined && <p className="text-sm text-gray-500">Choose an agent to see its players' transactions.</p>}
      {transactions.isError && (
        <div role="alert" className="rounded-lg border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-700">
          {apiErrorMessage(transactions.error, 'Could not load the transactions.')}
        </div>
      )}
      {transactions.isPending && agentId !== undefined && <p className="text-sm text-gray-500">Loading transactions…</p>}

      {report && (
        <div className="bg-white rounded-xl border border-gray-200 overflow-x-auto">
          <table className="min-w-full text-sm" aria-label="Customer transactions">
            <thead className="bg-gray-50 text-xs text-gray-500">
              <tr>
                <th scope="col" className="px-4 py-2 text-left font-medium">Date</th>
                <th scope="col" className="px-3 py-2 text-left font-medium">Player</th>
                <th scope="col" className="px-3 py-2 text-left font-medium">Agent</th>
                <th scope="col" className="px-3 py-2 text-left font-medium">Kind</th>
                <th scope="col" className="px-3 py-2 text-left font-medium">Description</th>
                <th scope="col" className="px-3 py-2 text-left font-medium">Entered by</th>
                <th scope="col" className="px-3 py-2 text-right font-medium">Credit</th>
                <th scope="col" className="px-3 py-2 text-right font-medium">Debit</th>
                <th scope="col" className="px-4 py-2 text-right font-medium">Balance</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-gray-100">
              {report.items.length === 0 && (
                <tr><td colSpan={9} className="px-4 py-8 text-center text-gray-500">No transactions in this period.</td></tr>
              )}
              {report.items.map((t) => (
                <tr key={t.id} data-testid="transaction-row">
                  <td className="px-4 py-2 whitespace-nowrap text-gray-700">{format(parseISO(t.transactionDate), 'MMM d, yyyy h:mm a')}</td>
                  <td className="px-3 py-2">
                    <button type="button" onClick={() => update({ player: String(t.customerId) })}
                      className="font-medium text-indigo-700 hover:underline" title="Only this player">
                      {t.customerLoginName}
                    </button>
                  </td>
                  <td className="px-3 py-2 text-gray-600">{t.agentLoginName}</td>
                  <td className="px-3 py-2 text-gray-700">
                    {CATEGORIES.find((c) => c.key === t.category)?.label ?? t.category}
                    <span className="text-gray-400"> · {t.type}</span>
                  </td>
                  <td className="px-3 py-2 text-gray-600">{t.description ?? ''}</td>
                  <td className="px-3 py-2 text-gray-600">{t.enteredBy}</td>
                  <td className="px-3 py-2 text-right text-green-700">{t.code === 'Credit' ? money(t.amount) : ''}</td>
                  <td className="px-3 py-2 text-right text-red-600">{t.code === 'Debit' ? money(t.amount) : ''}</td>
                  <td className="px-4 py-2 text-right text-gray-700">{money(t.balanceAfter)}</td>
                </tr>
              ))}
            </tbody>
            <tfoot className="bg-gray-50 border-t border-gray-200 font-semibold">
              <tr data-testid="transaction-totals">
                <th scope="row" colSpan={6} className="px-4 py-3 text-left">
                  {report.totalCount} transaction{report.totalCount === 1 ? '' : 's'} · net {money(report.totalCredits - report.totalDebits)}
                </th>
                <td className="px-3 py-3 text-right text-green-700">{money(report.totalCredits)}</td>
                <td className="px-3 py-3 text-right text-red-600">{money(report.totalDebits)}</td>
                <td />
              </tr>
            </tfoot>
          </table>
        </div>
      )}

      {report && pages > 1 && (
        <nav aria-label="Pages" className="flex items-center justify-end gap-2 text-sm">
          <button type="button" disabled={page <= 1} onClick={() => update({ page: page - 1 <= 1 ? null : String(page - 1) })}
            className="px-3 py-2 bg-white border border-gray-300 rounded-lg disabled:opacity-40">‹ Previous</button>
          <span data-testid="page-label">Page {page} of {pages}</span>
          <button type="button" disabled={page >= pages} onClick={() => update({ page: String(page + 1) })}
            className="px-3 py-2 bg-white border border-gray-300 rounded-lg disabled:opacity-40">Next ›</button>
        </nav>
      )}
    </div>
  );
}
