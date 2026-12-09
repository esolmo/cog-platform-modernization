import { useQuery } from '@tanstack/react-query';
import { format } from 'date-fns';
import { getSettledWagers } from '../../api/bettingApi';
import { apiErrorMessage } from '../../lib/apiError';
import { formatLeg, wagerNet } from '../../lib/wagerLeg';
import { localDay } from '../../lib/weeks';

const money = (n: number) => n.toLocaleString('en-US', { style: 'currency', currency: 'USD' });

const TYPE_LABELS: Record<string, string> = {
  Straight: 'Straight', Parlay: 'Parlay', Teaser: 'Teaser', IfBet: 'If Bet', Reverse: 'Reverse', ActionReverse: 'Action Reverse',
};

interface DayWagersProps {
  customerId: number;
  loginName: string;
  /** The report day, "2026-12-07". */
  day: string;
  onClose: () => void;
}

/** The bets behind one player's figure on one day: each graded bet, its legs, stake and result. */
export default function DayWagers({ customerId, loginName, day, onClose }: DayWagersProps) {
  const { start, end } = localDay(day);
  const wagers = useQuery({
    queryKey: ['day-wagers', customerId, day],
    queryFn: () => getSettledWagers(customerId, start, end),
  });
  const items = wagers.data?.items ?? [];
  const total = wagers.data?.totalCount ?? items.length;

  return (
    <section aria-label={`${loginName} bets`} className="bg-white rounded-xl shadow-sm border border-gray-200">
      <header className="flex items-center justify-between border-b border-gray-200 px-4 py-3">
        <h2 className="text-sm font-semibold text-gray-900">
          {loginName} · {format(start, 'EEEE, MMMM d')}
        </h2>
        <button type="button" onClick={onClose} className="text-sm text-gray-500 hover:text-gray-800">Close</button>
      </header>
      {wagers.isLoading && <p className="px-4 py-6 text-sm text-gray-500">Loading…</p>}
      {wagers.isError && (
        <p role="alert" className="px-4 py-6 text-sm text-red-600">{apiErrorMessage(wagers.error, 'Could not load the bets.')}</p>
      )}
      {wagers.isSuccess && items.length === 0 && (
        <p className="px-4 py-6 text-sm text-gray-500">No bets were graded that day.</p>
      )}
      {total > items.length && (
        <p className="px-4 pt-3 text-xs text-amber-700" data-testid="day-wagers-cut">
          Showing the latest {items.length} of {total} bets; the day total below covers only these.
        </p>
      )}
      {items.length > 0 && (
        <table className="w-full text-sm">
          <thead className="bg-gray-50 text-xs font-semibold uppercase tracking-wide text-gray-500">
            <tr>
              <th scope="col" className="px-4 py-2 text-left">Graded</th>
              <th scope="col" className="px-4 py-2 text-left">Bet</th>
              <th scope="col" className="px-4 py-2 text-right">Risk</th>
              <th scope="col" className="px-4 py-2 text-right">Result</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-gray-100">
            {items.map((wager) => {
              const net = wagerNet(wager);
              return (
                <tr key={wager.id} data-testid="day-wager" className="align-top">
                  <td className="px-4 py-2 text-gray-600">{wager.gradedAt ? format(new Date(wager.gradedAt), 'h:mm a') : ''}</td>
                  <td className="px-4 py-2">
                    <div className="font-medium text-gray-900">
                      {TYPE_LABELS[wager.wagerType] ?? wager.wagerType} #{wager.ticketNumber ?? wager.id} · {wager.status}
                    </div>
                    {wager.items.map((item) => (
                      <div key={item.id} className="text-xs text-gray-600">
                        {formatLeg(item)} <span className="text-gray-400">{item.awayTeam} @ {item.homeTeam} · {item.periodDescription}</span>
                      </div>
                    ))}
                  </td>
                  <td className="px-4 py-2 text-right">{money(wager.riskAmount)}</td>
                  <td className={`px-4 py-2 text-right font-semibold ${net > 0 ? 'text-green-700' : net < 0 ? 'text-red-600' : 'text-gray-500'}`}>
                    {money(net)}
                  </td>
                </tr>
              );
            })}
          </tbody>
          <tfoot className="bg-gray-50 font-semibold">
            <tr>
              <th scope="row" colSpan={3} className="px-4 py-2 text-left">Day total</th>
              <td className="px-4 py-2 text-right" data-testid="day-total">{money(items.reduce((sum, w) => sum + wagerNet(w), 0))}</td>
            </tr>
          </tfoot>
        </table>
      )}
    </section>
  );
}
