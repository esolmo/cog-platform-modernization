import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import PickPage from '../pages/PickPage';
import * as lotteryApiModule from '../api/lottery';

vi.mock('../api/lottery', () => ({
  lotteryApi: {
    getGames: vi.fn(),
    getDrawings: vi.fn(),
    purchaseTicket: vi.fn(),
    getMyTickets: vi.fn(),
    getTicket: vi.fn(),
    previewPicks: vi.fn(),
  },
}));

const drawing = (id: number, time: string) => ({
  id,
  lotteryGameId: 1,
  gameName: 'Pick 3',
  name: `Draw ${time}`,
  drawingDate: `2026-12-05T${time}:00`,
  timeZoneId: 'UTC',
  minutesToDraw: 5,
});

function renderPickPage() {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <MemoryRouter initialEntries={['/games/1/pick']}>
        <Routes>
          <Route path="/games/:gameId/pick" element={<PickPage />} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

describe('PickPage play date', () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-05T21:58:00Z'));
    vi.mocked(lotteryApiModule.lotteryApi.getDrawings).mockResolvedValue([
      drawing(1, '22:00'),
      drawing(2, '23:30'),
    ]);
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('defaults to tomorrow when the first drawing has closed for today', async () => {
    renderPickPage();
    await waitFor(() => expect(screen.getByLabelText('Play Date (UTC)')).toHaveValue('2026-12-06'));
  });

  it('moves to today when a drawing still open today is chosen', async () => {
    renderPickPage();
    await waitFor(() => expect(screen.getByLabelText('Play Date (UTC)')).toHaveValue('2026-12-06'));

    await userEvent.selectOptions(screen.getByLabelText('Drawing'), '2');

    await waitFor(() => expect(screen.getByLabelText('Play Date (UTC)')).toHaveValue('2026-12-05'));
  });
});
