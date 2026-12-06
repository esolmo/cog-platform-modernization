import { describe, it, expect, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import type { PickEntryDto, TicketDto } from '../api/lottery';
import * as lotteryApiModule from '../api/lottery';
import HistoryPage from '../pages/HistoryPage';
import TicketDetailPage from '../pages/TicketDetailPage';
import { formatPickNumbers, isWinningPick, ticketOutcome } from '../lib/ticketOutcome';

vi.mock('../api/lottery', () => ({
  lotteryApi: {
    getMyTickets: vi.fn(),
    getTicket: vi.fn(),
  },
}));

function pick(n1: number, n2: number, n3: number, n4 = 0, prize = 100): PickEntryDto {
  return { number1: n1, number2: n2, number3: n3, number4: n4, pickType: 'Straight', playCount: 1, amount: 1, cost: 1, prize };
}

function ticket(overrides: Partial<TicketDto> = {}): TicketDto {
  return {
    id: 41,
    drawingDetailId: 3,
    drawingName: 'Midday',
    dateToPlay: '2026-06-01T00:00:00Z',
    eventDate: '2026-06-01T16:00:00Z',
    total: 2,
    description: 'Jun-01 Midday STR 1-2-3',
    purchasedAt: '2026-06-01T09:00:00Z',
    picks: [pick(1, 2, 3), pick(4, 5, 6)],
    status: 'Pending',
    payout: null,
    gradedAt: null,
    winningNumbers: null,
    gameType: 'Pick3',
    ...overrides,
  };
}

function renderAt(path: string) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route path="/history" element={<HistoryPage />} />
          <Route path="/tickets/:id" element={<TicketDetailPage />} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

describe('ticket outcome helpers', () => {
  it('labels pending, won and lost tickets', () => {
    expect(ticketOutcome({ status: 'Pending', payout: null }).label).toBe('Pending');
    expect(ticketOutcome({ status: 'Won', payout: 116.67 }).label).toBe('Won $116.67');
    expect(ticketOutcome({ status: 'Lost', payout: 0 }).label).toBe('No win');
  });

  it('formats picks by the game, so a Pick 4 ending in 0 keeps four numbers', () => {
    expect(formatPickNumbers(pick(1, 2, 3, 0), 'Pick4')).toBe('1-2-3-0');
    expect(formatPickNumbers(pick(1, 2, 3, 0), 'Pick3')).toBe('1-2-3');
  });

  it('marks a pick as winning only when its numbers equal the draw, in order', () => {
    expect(isWinningPick(pick(1, 2, 3, 0), { gameType: 'Pick4', winningNumbers: '1230' })).toBe(true);
    expect(isWinningPick(pick(3, 2, 1), { gameType: 'Pick3', winningNumbers: '123' })).toBe(false);
    expect(isWinningPick(pick(1, 2, 3), { gameType: 'Pick3', winningNumbers: null })).toBe(false);
  });
});

describe('ticket pages', () => {
  it('shows each ticket\'s status in the history', async () => {
    vi.mocked(lotteryApiModule.lotteryApi.getMyTickets).mockResolvedValue([
      ticket({ id: 1 }),
      ticket({ id: 2, status: 'Won', payout: 100, winningNumbers: '123' }),
      ticket({ id: 3, status: 'Lost', payout: 0, winningNumbers: '999' }),
    ]);

    renderAt('/history');

    expect(await screen.findByTestId('ticket-1-status')).toHaveTextContent('Pending');
    expect(screen.getByTestId('ticket-2-status')).toHaveTextContent('Won $100.00');
    expect(screen.getByTestId('ticket-3-status')).toHaveTextContent('No win');
  });

  it('shows a graded ticket\'s result and highlights the winning pick', async () => {
    vi.mocked(lotteryApiModule.lotteryApi.getTicket).mockResolvedValue(
      ticket({ status: 'Won', payout: 100, gradedAt: '2026-06-01T16:05:00Z', winningNumbers: '123' }),
    );

    renderAt('/tickets/41');

    expect(await screen.findByTestId('ticket-status')).toHaveTextContent('Won $100.00');
    expect(screen.getByTestId('winning-numbers')).toHaveTextContent('1-2-3');
    expect(screen.getAllByTestId('winning-pick')).toHaveLength(1);
    expect(screen.getByTestId('winning-pick')).toHaveTextContent('1-2-3');
  });

  it('says a pending ticket is not drawn yet', async () => {
    vi.mocked(lotteryApiModule.lotteryApi.getTicket).mockResolvedValue(ticket());

    renderAt('/tickets/41');

    expect(await screen.findByTestId('winning-numbers')).toHaveTextContent('Not drawn yet');
    expect(screen.queryByTestId('winning-pick')).not.toBeInTheDocument();
  });
});
