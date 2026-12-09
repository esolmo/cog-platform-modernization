import { addDays, startOfDay } from 'date-fns';
import { weekAt, type Week } from './weeks';
import type { TransactionCategory } from '../types/accounts';

/** The legacy report's time frames. */
export const PERIODS = {
  'this-week': 'This week',
  'last-week': 'Last week',
  '30-days': 'Last 30 days',
  '90-days': 'Last 90 days',
} as const;
export type PeriodKey = keyof typeof PERIODS;

/** A period from the address; anything else (even an inherited name such as "toString") is this week. */
export function asPeriodKey(value: string | null): PeriodKey {
  return value !== null && Object.prototype.hasOwnProperty.call(PERIODS, value) ? (value as PeriodKey) : 'this-week';
}

export function periodRange(key: PeriodKey, now: Date = new Date()): Week {
  switch (key) {
    case 'last-week': return weekAt(-1, now);
    case '30-days': return { start: startOfDay(addDays(now, -29)), end: startOfDay(addDays(now, 1)) };
    case '90-days': return { start: startOfDay(addDays(now, -89)), end: startOfDay(addDays(now, 1)) };
    default: return weekAt(0, now);
  }
}

export const CATEGORIES: { key: TransactionCategory; label: string }[] = [
  { key: 'Deposit', label: 'Deposits' },
  { key: 'Withdrawal', label: 'Withdrawals' },
  { key: 'FreePlay', label: 'Free play' },
  { key: 'Adjustment', label: 'Adjustments' },
];
