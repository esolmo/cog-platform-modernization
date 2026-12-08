'use strict'

import { useState } from 'react'
import { format } from 'date-fns'
import { boardPoints, signedPrice } from '@/lib/odds'
import { useWagerDraftStore } from '@/stores/wagerDraftStore'
import type { Game, GamePeriod, LineSet, WagerItemType, WagerSide } from '@/types/betting'
import { NoOdds, OddsButton } from './OddsButton'

interface PeriodOption {
  description: string
  number: number
}

/** The periods some game has lines for, in period order ("Game", "1st Half", ...). */
function periodOptions(games: Game[]): PeriodOption[] {
  const byDescription = new Map<string, number>()
  for (const period of games.flatMap((game) => game.periods)) {
    if (period.lines === null) continue
    const known = byDescription.get(period.periodDescription)
    if (known === undefined || period.periodNumber < known) byDescription.set(period.periodDescription, period.periodNumber)
  }
  return [...byDescription.entries()]
    .map(([description, number]) => ({ description, number }))
    .sort((a, b) => a.number - b.number)
}

/** Games by the local day they start on, in the order given. */
function byDay(games: Game[]): { day: string; games: Game[] }[] {
  const days = new Map<string, Game[]>()
  for (const game of games) {
    const day = format(new Date(game.gameDate), 'EEEE, MMMM d')
    days.set(day, [...(days.get(day) ?? []), game])
  }
  return [...days.entries()].map(([day, dayGames]) => ({ day, games: dayGames }))
}

/** A price in parentheses for the read-out label, or nothing for a teaser-only line. */
function inParens(price: number | null): string {
  return price === null ? '' : ` (${signedPrice(price)})`
}

const COLUMNS = 'grid grid-cols-[minmax(0,1fr)_4.5rem_4.5rem_4.5rem] gap-2 sm:grid-cols-[minmax(0,1fr)_6rem_6rem_6rem]'

/**
 * The sportsbook board: a sport's games by day, one row per game with its spread, total and
 * moneyline prices (away on top, home below). Picking a price puts it on the slip without leaving
 * the board; a game takes one pick per period.
 */
export function GameBoard({ games }: { games: Game[] }): React.ReactElement {
  const options = periodOptions(games)
  const [chosenPeriod, setChosenPeriod] = useState<string | null>(null)
  const period = options.find((option) => option.description === chosenPeriod)?.description ?? options[0]?.description ?? null

  return (
    <div className="space-y-6">
      {options.length > 1 && (
        <div role="group" aria-label="Period" className="flex flex-wrap gap-2">
          {options.map((option) => (
            <button
              key={option.description}
              type="button"
              aria-pressed={option.description === period}
              onClick={() => setChosenPeriod(option.description)}
              className={`rounded-full px-4 py-1.5 text-sm font-medium transition-colors ${
                option.description === period
                  ? 'bg-slate-900 text-white'
                  : 'bg-white text-slate-700 ring-1 ring-slate-200 hover:bg-slate-50'
              }`}
            >
              {option.description}
            </button>
          ))}
        </div>
      )}

      {byDay(games).map(({ day, games: dayGames }) => (
        <section key={day} aria-label={day} className="overflow-hidden rounded-xl bg-white shadow-sm ring-1 ring-slate-200">
          <div className={`${COLUMNS} items-center bg-slate-800 px-4 py-2 text-xs font-semibold uppercase tracking-wide text-slate-200`}>
            <h2 className="truncate">{day}</h2>
            <span className="text-center">Spread</span>
            <span className="text-center">Total</span>
            <span className="text-center">Moneyline</span>
          </div>
          <ul className="divide-y divide-slate-100">
            {dayGames.map((game) => (
              <GameRow key={game.id} game={game} period={game.periods.find((p) => p.periodDescription === period && p.lines !== null) ?? null} />
            ))}
          </ul>
        </section>
      ))}
    </div>
  )
}

function GameRow({ game, period }: { game: Game; period: GamePeriod | null }): React.ReactElement {
  return (
    <li className={`${COLUMNS} items-center px-4 py-3`} data-testid="game-row">
      <div className="min-w-0">
        <div className="mb-1 flex gap-2 text-xs text-slate-500">
          <span>{format(new Date(game.gameDate), 'h:mm a')}</span>
          {game.rotationNumber && <span className="font-mono">#{game.rotationNumber}</span>}
        </div>
        <div className="truncate text-sm font-semibold text-slate-900">{game.awayTeam}</div>
        <div className="truncate text-sm font-semibold text-slate-900">{game.homeTeam}</div>
      </div>
      {period?.lines ? (
        <PeriodPrices game={game} period={period} lines={period.lines} />
      ) : (
        <p className="col-span-3 text-center text-xs italic text-slate-400">Lines not yet available</p>
      )}
    </li>
  )
}

function PeriodPrices({ game, period, lines }: { game: Game; period: GamePeriod; lines: LineSet }): React.ReactElement {
  const items = useWagerDraftStore((state) => state.items)
  const addItem = useWagerDraftStore((state) => state.addItem)
  const removeItem = useWagerDraftStore((state) => state.removeItem)

  const isPicked = (itemType: WagerItemType, side: WagerSide): boolean =>
    items.some((item) => item.gamePeriodId === period.id && item.itemType === itemType && item.side === side)
  const toggle = (itemType: WagerItemType, side: WagerSide, line: number) => (): void => {
    if (isPicked(itemType, side)) {
      removeItem(period.id)
      return
    }
    addItem({
      gamePeriodId: period.id,
      homeTeam: game.homeTeam,
      awayTeam: game.awayTeam,
      periodDescription: period.periodDescription,
      itemType,
      side,
      line,
    })
  }

  // A market is offered only when it has a number to bet on. The spread is the home team's.
  const spread = lines.offeringSpread ? lines.spread : null
  const total = lines.offeringTotal ? lines.total : null
  const awayMoneyLine = lines.offeringMoneyLine ? lines.awayMoneyLine : null
  const homeMoneyLine = lines.offeringMoneyLine ? lines.homeMoneyLine : null
  const spreadPrice = lines.spreadJuice === null ? null : signedPrice(lines.spreadJuice)

  return (
    <>
      <div className="space-y-1.5">
        {spread === null ? (
          <><NoOdds /><NoOdds /></>
        ) : (
          <>
            <OddsButton
              main={boardPoints(-spread)} price={spreadPrice} selected={isPicked('Spread', 'Away')}
              label={`${game.awayTeam} ${boardPoints(-spread)}${inParens(lines.spreadJuice)}`}
              onClick={toggle('Spread', 'Away', -spread)}
            />
            <OddsButton
              main={boardPoints(spread)} price={spreadPrice} selected={isPicked('Spread', 'Home')}
              label={`${game.homeTeam} ${boardPoints(spread)}${inParens(lines.spreadJuice)}`}
              onClick={toggle('Spread', 'Home', spread)}
            />
          </>
        )}
      </div>
      <div className="space-y-1.5">
        {total === null ? (
          <><NoOdds /><NoOdds /></>
        ) : (
          <>
            <OddsButton
              main={`O ${total}`} price={lines.overJuice === null ? null : signedPrice(lines.overJuice)}
              selected={isPicked('Total', 'Over')} label={`Over ${total}${inParens(lines.overJuice)}`}
              onClick={toggle('Total', 'Over', total)}
            />
            <OddsButton
              main={`U ${total}`} price={lines.underJuice === null ? null : signedPrice(lines.underJuice)}
              selected={isPicked('Total', 'Under')} label={`Under ${total}${inParens(lines.underJuice)}`}
              onClick={toggle('Total', 'Under', total)}
            />
          </>
        )}
      </div>
      <div className="space-y-1.5">
        {awayMoneyLine === null || homeMoneyLine === null ? (
          <><NoOdds /><NoOdds /></>
        ) : (
          <>
            <OddsButton
              main={signedPrice(awayMoneyLine)} selected={isPicked('MoneyLine', 'Away')}
              label={`${game.awayTeam} ML ${signedPrice(awayMoneyLine)}`}
              onClick={toggle('MoneyLine', 'Away', awayMoneyLine)}
            />
            <OddsButton
              main={signedPrice(homeMoneyLine)} selected={isPicked('MoneyLine', 'Home')}
              label={`${game.homeTeam} ML ${signedPrice(homeMoneyLine)}`}
              onClick={toggle('MoneyLine', 'Home', homeMoneyLine)}
            />
          </>
        )}
      </div>
    </>
  )
}
