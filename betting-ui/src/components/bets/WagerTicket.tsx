'use strict'

import { format } from 'date-fns'
import { formatWagerLeg } from '@/lib/formatWagerLeg'
import { money, signedMoney } from '@/lib/money'
import { WAGER_STATUS_LABELS, WAGER_TYPE_LABELS, wagerNet } from '@/lib/wagerTypes'
import type { Wager, WagerStatus } from '@/types/betting'

const STATUS_STYLES: Record<WagerStatus, string> = {
  Pending: 'bg-amber-100 text-amber-800',
  Won: 'bg-emerald-100 text-emerald-800',
  Lost: 'bg-rose-100 text-rose-800',
  Push: 'bg-slate-100 text-slate-700',
  Cancelled: 'bg-slate-100 text-slate-700',
  NoAction: 'bg-slate-100 text-slate-700',
}

/** One of the player's bets: its plays, stake and what it wins, or what it did. */
export function WagerTicket({ wager }: { wager: Wager }): React.ReactElement {
  const settled = wager.status !== 'Pending'
  const net = wagerNet(wager)
  const legs = [...wager.items].sort((a, b) => a.legNumber - b.legNumber)

  return (
    <article aria-label={`Bet #${wager.id}`} className="rounded-xl bg-white shadow-sm ring-1 ring-slate-200">
      <header className="flex items-center justify-between gap-3 border-b border-slate-100 px-4 py-2.5">
        <div className="text-sm">
          <span className="font-semibold text-slate-900">
            {WAGER_TYPE_LABELS[wager.wagerType]}
            {wager.teaser && ` · ${wager.teaser.name}`}
          </span>
          {/* The bet's number, as the placed banner gives it (the ticket number is a long internal key). */}
          <span className="ml-2 text-xs text-slate-400">Bet #{wager.id}</span>
        </div>
        <span className={`rounded-full px-2.5 py-0.5 text-xs font-semibold ${STATUS_STYLES[wager.status]}`}>
          {WAGER_STATUS_LABELS[wager.status]}
        </span>
      </header>
      <ul className="divide-y divide-slate-50 px-4">
        {legs.map((leg) => (
          <li key={leg.id} className="flex items-center justify-between gap-3 py-2">
            <div className="min-w-0">
              <div className="text-sm font-medium text-slate-900">{formatWagerLeg(leg)}</div>
              <div className="truncate text-xs text-slate-500">
                {leg.awayTeam} @ {leg.homeTeam} · {leg.periodDescription}
              </div>
            </div>
            {settled && leg.status !== 'Pending' && (
              <span className="shrink-0 text-xs text-slate-500">{WAGER_STATUS_LABELS[leg.status]}</span>
            )}
          </li>
        ))}
      </ul>
      <footer className="flex flex-wrap items-center justify-between gap-2 rounded-b-xl bg-slate-50 px-4 py-2.5 text-xs text-slate-600">
        <span>
          Placed {format(new Date(wager.createdAt), 'EEE MMM d, h:mm a')}
          {wager.gradedAt && ` · Settled ${format(new Date(wager.gradedAt), 'EEE MMM d, h:mm a')}`}
        </span>
        <span className="text-sm">
          Risk <span className="font-semibold text-slate-900">{money(wager.riskAmount)}</span>
          {settled ? (
            <>
              {' · '}
              <span data-testid="wager-net" className={`font-semibold ${net > 0 ? 'text-emerald-700' : net < 0 ? 'text-rose-700' : 'text-slate-700'}`}>
                {signedMoney(net)}
              </span>
            </>
          ) : (
            <>
              {' · To win '}
              <span className="font-semibold text-emerald-700">{money(wager.winAmount)}</span>
            </>
          )}
        </span>
      </footer>
    </article>
  )
}
