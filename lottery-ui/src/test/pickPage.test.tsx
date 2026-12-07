import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { AxiosError, AxiosHeaders } from 'axios';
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

const api = vi.mocked(lotteryApiModule.lotteryApi);

const drawing = (id: number, drawingDate: string) => ({
  id,
  lotteryGameId: 1,
  gameName: 'Pick 3',
  name: `Draw ${id}`,
  drawingDate,
  timeZoneId: 'UTC',
  minutesToDraw: 5,
});

const salesClosed = new AxiosError('Request failed', 'ERR_BAD_REQUEST', undefined, undefined, {
  status: 422,
  statusText: '',
  data: { error: 'Sales for this drawing closed 5 minutes before the draw.', code: 'SALES_CLOSED' },
  headers: {},
  config: { headers: new AxiosHeaders() },
});

function renderPickPage() {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } });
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

const playDate = () => screen.getByLabelText('Play Date (UTC)');

describe('PickPage play date', () => {
  beforeEach(() => {
    vi.resetAllMocks();
    api.getDrawings.mockResolvedValue([drawing(1, '2026-12-05T22:00:00'), drawing(2, '2026-12-09T22:00:00')]);
    api.getGames.mockResolvedValue([]);
  });

  it("defaults to the first drawing's own date", async () => {
    renderPickPage();
    await waitFor(() => expect(playDate()).toHaveValue('2026-12-05'));
  });

  it('follows the chosen drawing, and that date is the one sent', async () => {
    api.purchaseTicket.mockReturnValue(new Promise(() => {}));
    renderPickPage();
    await waitFor(() => expect(playDate()).toHaveValue('2026-12-05'));

    await userEvent.selectOptions(screen.getByLabelText('Drawing'), '2');
    await waitFor(() => expect(playDate()).toHaveValue('2026-12-09'));
    await userEvent.click(screen.getByRole('button', { name: 'Purchase Ticket' }));

    await waitFor(() => expect(api.purchaseTicket).toHaveBeenCalled());
    expect(api.purchaseTicket.mock.calls[0][0]).toMatchObject({ drawingDetailId: 2, dateToPlay: '2026-12-09' });
  });

  it("shows the server's reason and refreshes the drawings when the drawing has closed", async () => {
    api.purchaseTicket.mockRejectedValue(salesClosed);
    renderPickPage();
    await waitFor(() => expect(playDate()).toHaveValue('2026-12-05'));

    // After the refresh only the later drawing is still on sale.
    api.getDrawings.mockResolvedValue([drawing(2, '2026-12-09T22:00:00')]);
    await userEvent.click(screen.getByRole('button', { name: 'Purchase Ticket' }));

    expect(await screen.findByText('Sales for this drawing closed 5 minutes before the draw.')).toBeInTheDocument();
    await waitFor(() => expect(playDate()).toHaveValue('2026-12-09'));
    expect(api.getDrawings).toHaveBeenCalledTimes(2);
  });
});

describe('PickPage prizes', () => {
  beforeEach(() => {
    vi.resetAllMocks();
    api.getDrawings.mockResolvedValue([drawing(1, '2026-12-05T22:00:00')]);
  });

  it("says what the game's straight and boxed picks pay", async () => {
    api.getGames.mockResolvedValue([{
      id: 1, name: 'Pick 3', gameType: 'Pick3', isActive: true, straightPrizeMultiplier: 600, boxedPrizeMultiplier: 90,
    }]);
    renderPickPage();

    expect(await screen.findByTestId('pick-prizes')).toHaveTextContent(
      'Straight pays 600× the amount. Boxed splits the amount over the permutations; the winning one pays 90× its share.');
  });
});
