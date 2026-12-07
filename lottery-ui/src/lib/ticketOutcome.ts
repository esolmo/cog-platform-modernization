import type { PickEntryDto, TicketDto } from '../api/lottery';

/** How many numbers a pick has in the ticket's game (a Pick 4 pick can end in 0). */
export function digitCount(gameType: TicketDto['gameType']): 3 | 4 {
  return gameType === 'Pick4' ? 4 : 3;
}

/** The pick's numbers as "1-2-3" (Pick 3) or "1-2-3-0" (Pick 4). */
export function formatPickNumbers(pick: PickEntryDto, gameType: TicketDto['gameType']): string {
  const numbers = [pick.number1, pick.number2, pick.number3, pick.number4];
  return numbers.slice(0, digitCount(gameType)).join('-');
}

/** Whether the pick's numbers equal the drawn digits in order (boxed picks are stored per permutation). */
export function isWinningPick(pick: PickEntryDto, ticket: Pick<TicketDto, 'gameType' | 'winningNumbers'>): boolean {
  const drawn = ticket.winningNumbers;
  if (!drawn) return false;
  const numbers = [pick.number1, pick.number2, pick.number3, pick.number4].slice(0, digitCount(ticket.gameType));
  return numbers.join('') === drawn;
}

export interface TicketOutcome {
  label: string;
  /** Tailwind classes for the badge. */
  className: string;
}

/** The ticket's status as a badge: pending, won (with the payout) or lost. */
export function ticketOutcome(ticket: Pick<TicketDto, 'status' | 'payout'>): TicketOutcome {
  switch (ticket.status) {
    case 'Won':
      return { label: `Won $${(ticket.payout ?? 0).toFixed(2)}`, className: 'bg-green-100 text-green-800' };
    case 'Lost':
      return { label: 'No win', className: 'bg-gray-100 text-gray-600' };
    default:
      return { label: 'Pending', className: 'bg-amber-100 text-amber-800' };
  }
}
