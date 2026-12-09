import { useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { getAgentMakeup } from '../api/accountsApi';
import { getWeeklyFigures } from '../api/bettingApi';
import { userTimeZone, weekAt } from '../lib/weeks';

const money = (n: number) => n.toLocaleString('en-US', { style: 'currency', currency: 'USD', maximumFractionDigits: 0 });

interface AgentHeaderFiguresProps {
  agentId: number;
  agentName: string;
}

function Figure({ label, value, testId }: { label: string; value: string; testId: string }) {
  return (
    <div className="bg-white rounded-xl border border-gray-200 p-4">
      <p className="text-xs text-gray-500">{label}</p>
      <p className="text-xl font-semibold text-gray-900" data-testid={testId}>{value}</p>
    </div>
  );
}

/**
 * The legacy agent menu's header (AgMenu.asp): the current agent, what its players won or lost
 * this week and how many played, and the agent's makeup ("N/A" when there is none).
 */
export default function AgentHeaderFigures({ agentId, agentName }: AgentHeaderFiguresProps) {
  const week = useMemo(() => weekAt(0), []);
  const timeZone = userTimeZone();
  const figures = useQuery({
    queryKey: ['weekly-figures', week.start.toISOString(), timeZone, agentId],
    queryFn: () => getWeeklyFigures({ from: week.start, to: week.end, timeZone, agentId }),
  });
  const makeup = useQuery({ queryKey: ['agent-makeup', agentId], queryFn: () => getAgentMakeup(agentId) });

  const weekTotal = figures.isError ? 'n/a' : figures.data ? money(figures.data.total) : '…';
  const weekPlayers = figures.isError ? 'n/a' : figures.data ? String(figures.data.players.filter((p) => p.settledCount > 0).length) : '…';
  const agentMakeup = makeup.isError ? 'n/a'
    : makeup.data ? (makeup.data.currentMakeup === 0 ? 'N/A' : money(makeup.data.currentMakeup)) : '…';

  return (
    <section aria-label="Agent figures" className="grid grid-cols-2 lg:grid-cols-4 gap-4">
      <Figure label="Current agent" value={agentName} testId="header-agent" />
      <Figure label="Week total" value={weekTotal} testId="header-week-total" />
      <Figure label="Weekly players" value={weekPlayers} testId="header-week-players" />
      <Figure label="Agent makeup" value={agentMakeup} testId="header-makeup" />
    </section>
  );
}
