import { useMemo, useState, type FormEvent } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { format, parseISO } from 'date-fns';
import { getCustomerByLogin, getIpReport } from '../../api/accountsApi';
import { apiErrorMessage } from '../../lib/apiError';
import { IP_PERIODS, ipDays, looksLikeIp } from '../../lib/ipChecker';
import { useAgentNames } from '../../lib/useAgentNames';
import { useAuthStore } from '../../stores/authStore';
import AgentSelect from '../../components/AgentSelect';
import type { IpAddressGroup } from '../../types/accounts';

const when = (iso: string) => format(parseISO(iso), 'MMM d, h:mm a');

function idParam(value: string | null): number | undefined {
  const parsed = Number.parseInt(value ?? '', 10);
  return Number.isInteger(parsed) && parsed > 0 ? parsed : undefined;
}

interface AddressCardProps {
  group: IpAddressGroup;
  onPlayer: (customerId: number) => void;
  onAddress: (ip: string) => void;
}

function AddressCard({ group, onPlayer, onAddress }: AddressCardProps) {
  return (
    <section aria-label={group.ipAddress} className="bg-white rounded-xl border border-gray-200 overflow-hidden">
      <header className="flex flex-wrap items-baseline justify-between gap-2 px-4 py-3 bg-gray-50 border-b border-gray-200">
        <h2 className="font-semibold text-gray-900">
          <button type="button" onClick={() => onAddress(group.ipAddress)} className="font-mono hover:underline" title="Only this address">
            {group.ipAddress}
          </button>
          <span className="ml-2 text-sm font-normal text-gray-500">
            {group.players.length} player{group.players.length === 1 ? '' : 's'}
          </span>
        </h2>
        <p className="text-sm text-gray-500">{when(group.firstAt)} – {when(group.lastAt)}</p>
      </header>
      <table className="min-w-full text-sm" aria-label={`Players on ${group.ipAddress}`}>
        <thead className="text-xs text-gray-500">
          <tr>
            <th scope="col" className="px-4 py-2 text-left font-medium">Player</th>
            <th scope="col" className="px-3 py-2 text-left font-medium">Agent</th>
            <th scope="col" className="px-3 py-2 text-right font-medium">Sign-ins</th>
            <th scope="col" className="px-3 py-2 text-left font-medium">First</th>
            <th scope="col" className="px-4 py-2 text-left font-medium">Last</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-gray-100">
          {group.players.map((player) => (
            <tr key={player.customerId} data-testid="ip-player">
              <td className="px-4 py-2">
                <button type="button" onClick={() => onPlayer(player.customerId)}
                  className="font-medium text-indigo-700 hover:underline" title="Every address this player used">
                  {player.loginName}
                </button>
              </td>
              <td className="px-3 py-2 text-gray-600">{player.agentLoginName}</td>
              <td className="px-3 py-2 text-right">{player.logins}</td>
              <td className="px-3 py-2 text-gray-600">{when(player.firstAt)}</td>
              <td className="px-4 py-2 text-gray-600">{when(player.lastAt)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </section>
  );
}

/**
 * IP Checker (legacy AgIpReport.asp): which of the agent's players signed in from the same
 * address. By default the addresses two or more players shared; a player's search lists every
 * address it used, an address's search the players on it. Filters live in the address bar.
 */
export default function IpCheckerPage() {
  const ownAgentId = useAuthStore((s) => s.agentId);
  const [params, setParams] = useSearchParams();
  const agentFilter = idParam(params.get('agent'));
  const playerFilter = idParam(params.get('player'));
  const ipFilter = playerFilter === undefined ? params.get('ip')?.trim() || undefined : undefined;
  const days = ipDays(params.get('days'));
  const [search, setSearch] = useState('');
  const [searchError, setSearchError] = useState<string | null>(null);

  const names = useAgentNames(ownAgentId);
  const agentChoices = useMemo(() => (names.data ? [...names.data.entries()] : []), [names.data]);
  const agentId = agentFilter ?? ownAgentId ?? undefined;

  const report = useQuery({
    queryKey: ['ip-report', agentId, days, playerFilter ?? null, ipFilter ?? null],
    queryFn: () => getIpReport(agentId!, { days, customerId: playerFilter, ipAddress: ipFilter }),
    enabled: agentId !== undefined,
  });

  const update = (changes: Record<string, string | null>) => {
    const next = new URLSearchParams(params);
    Object.entries(changes).forEach(([key, value]) => (value === null ? next.delete(key) : next.set(key, value)));
    setParams(next);
  };
  const showPlayer = (customerId: number) => update({ player: String(customerId), ip: null });
  const showAddress = (ip: string) => update({ ip, player: null });

  const submitSearch = async (event: FormEvent) => {
    event.preventDefault();
    const text = search.trim();
    setSearchError(null);
    if (text === '') return;
    if (looksLikeIp(text)) { showAddress(text); return; }
    try {
      const customer = await getCustomerByLogin(text);
      showPlayer(customer.id);
    } catch (error) {
      setSearchError(apiErrorMessage(error, `No player or address "${text}".`));
    }
  };

  const playerName = playerFilter === undefined ? null
    : report.data?.addresses.flatMap((a) => a.players).find((p) => p.customerId === playerFilter)?.loginName ?? `Player #${playerFilter}`;
  const heading = playerName ? `Addresses ${playerName} signed in from`
    : ipFilter ? `Players who signed in from ${ipFilter}`
    : 'Addresses two or more players shared';

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold text-gray-900">IP Checker</h1>
          <p className="text-sm text-gray-500 mt-0.5">Which of your players signed in from the same address.</p>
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
            value={days}
            onChange={(e) => update({ days: Number(e.target.value) === 7 ? null : e.target.value })}
            className="rounded-lg border border-gray-300 bg-white px-3 py-2 text-sm"
          >
            {IP_PERIODS.map((p) => <option key={p.days} value={p.days}>{p.label}</option>)}
          </select>
        </div>
      </div>

      <form onSubmit={(e) => void submitSearch(e)} className="flex flex-wrap items-center gap-2" role="search">
        <input
          aria-label="Player or IP address"
          placeholder="Player login or IP address"
          value={search}
          onChange={(e) => setSearch(e.target.value)}
          className="w-64 rounded-lg border border-gray-300 px-3 py-2 text-sm"
        />
        <button type="submit" className="px-3 py-2 text-sm text-white bg-indigo-600 rounded-lg hover:bg-indigo-700">Search</button>
        {(playerFilter !== undefined || ipFilter !== undefined) && (
          <button type="button" onClick={() => update({ player: null, ip: null })}
            className="px-3 py-2 text-sm bg-white border border-gray-300 rounded-lg hover:bg-gray-50">
            Show shared addresses
          </button>
        )}
        {searchError && <p role="alert" className="text-sm text-red-600">{searchError}</p>}
      </form>

      <p className="rounded-lg border border-amber-200 bg-amber-50 px-4 py-3 text-sm text-amber-800">
        Some providers give many customers the same address, so a shared address is not proof of anything wrong.
      </p>

      {agentId === undefined && <p className="text-sm text-gray-500">Choose an agent to check its players.</p>}
      {report.isError && (
        <div role="alert" className="rounded-lg border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-700">
          {apiErrorMessage(report.error, 'Could not load the IP report.')}
        </div>
      )}
      {report.isPending && agentId !== undefined && <p className="text-sm text-gray-500">Loading the IP report…</p>}

      {report.data && (
        <>
          <h2 className="text-lg font-semibold text-gray-800" data-testid="ip-heading">{heading}</h2>
          {report.data.addresses.length === 0
            ? <p className="rounded-xl border border-gray-200 bg-white px-4 py-8 text-center text-sm text-gray-500">Nothing found in this period.</p>
            : report.data.addresses.map((group) => (
              <AddressCard key={group.ipAddress} group={group} onPlayer={showPlayer} onAddress={showAddress} />
            ))}
        </>
      )}
    </div>
  );
}
