import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { AxiosError, AxiosHeaders } from 'axios';
import * as lotteryApiModule from '../api/lottery';
import type { GamePrizes } from '../api/lottery';
import GamesPage from '../pages/GamesPage';
import PrizesPage from '../pages/PrizesPage';
import { formatMultiplier, prizeMultiplierError } from '../lib/prizes';

vi.mock('../api/lottery', () => ({
  lotteryApi: {
    getGames: vi.fn(),
    getPrizes: vi.fn(),
    updatePrizes: vi.fn(),
  },
}));
const api = vi.mocked(lotteryApiModule.lotteryApi);

function renderPage(ui: React.ReactElement) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <MemoryRouter>{ui}</MemoryRouter>
    </QueryClientProvider>,
  );
}

function game(overrides: Partial<GamePrizes> = {}): GamePrizes {
  return {
    id: 1, name: 'Pick 3', gameType: 'Pick3', isActive: true, straightPrizeMultiplier: 100, boxedPrizeMultiplier: 100,
    prizesUpdatedAt: null, prizesUpdatedBy: null, ...overrides,
  };
}

beforeEach(() => vi.resetAllMocks());

describe('prize helpers', () => {
  it('formats multipliers without trailing zeros', () => {
    expect(formatMultiplier(100)).toBe('100×');
    expect(formatMultiplier(87.5)).toBe('87.5×');
  });

  it.each([
    ['100', null],
    ['1', null],
    ['10000', null],
    ['87.25', null],
    ['0.5', 'Straight multiplier must be between 1 and 10000.'],
    ['10000.01', 'Straight multiplier must be between 1 and 10000.'],
    ['1.234', 'Straight multiplier must be a number with at most 2 decimals.'],
    ['', 'Straight multiplier must be a number with at most 2 decimals.'],
    ['-5', 'Straight multiplier must be a number with at most 2 decimals.'],
    ['1e3', 'Straight multiplier must be a number with at most 2 decimals.'],
  ])('validates %j', (value, expected) => {
    expect(prizeMultiplierError(value, 'Straight')).toBe(expected);
  });
});

describe('GamesPage prizes', () => {
  it('shows customers what each game pays', async () => {
    api.getGames.mockResolvedValue([game({ straightPrizeMultiplier: 600, boxedPrizeMultiplier: 95.5 })]);
    renderPage(<GamesPage />);

    expect(await screen.findByTestId('game-1-prizes')).toHaveTextContent('Straight pays 600× · Boxed pays 95.5×');
  });
});

describe('PrizesPage', () => {
  it('saves new multipliers and reports them', async () => {
    api.getPrizes.mockResolvedValue([game()]);
    api.updatePrizes.mockResolvedValue(game({
      straightPrizeMultiplier: 600, boxedPrizeMultiplier: 90, prizesUpdatedAt: '2026-12-06T10:00:00Z', prizesUpdatedBy: 'lotterymgr1',
    }));
    renderPage(<PrizesPage />);

    const straight = await screen.findByLabelText('Straight pays (×)');
    await userEvent.clear(straight);
    await userEvent.type(straight, '600');
    const boxed = screen.getByLabelText('Boxed pays (×)');
    await userEvent.clear(boxed);
    await userEvent.type(boxed, '90');
    await userEvent.click(screen.getByRole('button', { name: 'Save prizes' }));

    expect(api.updatePrizes).toHaveBeenCalledWith(1, 600, 90);
    expect(await screen.findByRole('status')).toHaveTextContent('Saved: straight pays 600×, boxed 90×.');
  });

  it('will not save an out-of-range multiplier, nor an unchanged one', async () => {
    api.getPrizes.mockResolvedValue([game({ prizesUpdatedAt: '2026-12-06T10:00:00Z', prizesUpdatedBy: 'admin1' })]);
    renderPage(<PrizesPage />);

    expect(await screen.findByText(/Changed by admin1/)).toBeInTheDocument();
    const save = screen.getByRole('button', { name: 'Save prizes' });
    expect(save).toBeDisabled();

    const straight = screen.getByLabelText('Straight pays (×)');
    await userEvent.clear(straight);
    await userEvent.type(straight, '0');

    expect(screen.getByText('Straight multiplier must be between 1 and 10000.')).toBeInTheDocument();
    expect(save).toBeDisabled();
    expect(api.updatePrizes).not.toHaveBeenCalled();
  });

  it('shows the error the service returns', async () => {
    api.getPrizes.mockResolvedValue([game()]);
    api.updatePrizes.mockRejectedValue(new AxiosError('failed', '403', undefined, undefined, {
      status: 403, statusText: '', headers: {}, config: { headers: new AxiosHeaders() },
      data: { error: 'Only Admin or LotteryManager can see and change prizes.' },
    }));
    renderPage(<PrizesPage />);

    const boxed = await screen.findByLabelText('Boxed pays (×)');
    await userEvent.clear(boxed);
    await userEvent.type(boxed, '80');
    await userEvent.click(screen.getByRole('button', { name: 'Save prizes' }));

    expect(await screen.findByText('Only Admin or LotteryManager can see and change prizes.')).toBeInTheDocument();
  });
});
