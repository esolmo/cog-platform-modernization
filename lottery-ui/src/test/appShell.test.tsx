import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { AxiosError, AxiosHeaders } from 'axios';
import * as lotteryApiModule from '../api/lottery';
import type { TicketDto } from '../api/lottery';
import App from '../App';
import HistoryPage from '../pages/HistoryPage';
import LoginPage from '../pages/LoginPage';
import PickPage from '../pages/PickPage';
import PrizesPage from '../pages/PrizesPage';
import TicketDetailPage from '../pages/TicketDetailPage';
import { AccountMenu } from '../components/AccountMenu';
import { useAuthStore } from '../stores/authStore';

vi.mock('../api/lottery', () => ({
  lotteryApi: {
    login: vi.fn(),
    getGames: vi.fn(),
    getDrawings: vi.fn(),
    getMyTickets: vi.fn(),
    getTicket: vi.fn(),
    getPrizes: vi.fn(),
    updatePrizes: vi.fn(),
    getRecentResults: vi.fn(),
    purchaseTicket: vi.fn(),
    previewPicks: vi.fn(),
  },
}));
const api = vi.mocked(lotteryApiModule.lotteryApi);

function failure(status: number, data: unknown = {}) {
  return new AxiosError('failed', String(status), undefined, undefined, {
    status, statusText: '', headers: {}, config: { headers: new AxiosHeaders() }, data,
  });
}

function withProviders(ui: React.ReactNode, path: string, routePath: string) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route path={routePath} element={ui} />
          <Route path="/login" element={<p>login page</p>} />
          <Route path="/games" element={<p>games page</p>} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

function renderApp(path: string) {
  window.history.pushState({}, '', path);
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><App /></QueryClientProvider>);
}

const asCustomer = () => useAuthStore.getState().login('a', 'r', 'player01', ['CustomerWeb'], 'Customer');
const asManager = () => useAuthStore.getState().login('a', 'r', 'lotto1', ['LotteryManager'], 'Employee');

function ticket(overrides: Partial<TicketDto> = {}): TicketDto {
  return {
    id: 41, drawingDetailId: 3, drawingName: 'Midday', dateToPlay: '2026-06-01T00:00:00Z',
    eventDate: '2026-06-01T16:00:00Z', total: 2, description: 'Jun-01 Midday BOX 1-2-3',
    purchasedAt: '2026-06-01T09:00:00Z',
    picks: [{ number1: 1, number2: 2, number3: 3, number4: 0, pickType: 'Boxed', playCount: 6, amount: 1, cost: 1, prize: 80 }],
    status: 'Pending', payout: null, gradedAt: null, winningNumbers: null, gameType: 'Pick3',
    ...overrides,
  };
}

beforeEach(() => {
  vi.resetAllMocks();
  useAuthStore.getState().logout();
  api.getGames.mockResolvedValue([]);
  api.getMyTickets.mockResolvedValue([]);
  api.getPrizes.mockResolvedValue([]);
  api.getRecentResults.mockResolvedValue([]);
});

describe('App routes', () => {
  it('sends an anonymous visitor to the login page', async () => {
    renderApp('/games');
    expect(await screen.findByRole('heading', { name: 'COG Lottery' })).toBeInTheDocument();
    expect(screen.getByLabelText('Username')).toBeInTheDocument();
  });

  it('opens the games list from the root and from an unknown path', async () => {
    asCustomer();
    renderApp('/');
    expect(await screen.findByRole('link', { name: 'My Tickets' })).toBeInTheDocument();
    expect(window.location.pathname).toBe('/games');

    window.history.pushState({}, '', '/no-such-page');
    renderApp('/no-such-page');
    await waitFor(() => expect(window.location.pathname).toBe('/games'));
  });

  it('keeps a customer out of the results and prizes screens', async () => {
    asCustomer();
    renderApp('/prizes');
    await waitFor(() => expect(window.location.pathname).toBe('/games'));
    expect(api.getPrizes).not.toHaveBeenCalled();
  });

  it('opens the prizes screen for a lottery manager', async () => {
    asManager();
    renderApp('/prizes');
    await waitFor(() => expect(api.getPrizes).toHaveBeenCalled());
    expect(window.location.pathname).toBe('/prizes');
  });
});

describe('AccountMenu', () => {
  it('shows a customer their tickets and name, but no manager links', () => {
    asCustomer();
    withProviders(<AccountMenu />, '/games/menu', '/games/menu');
    expect(screen.getByRole('link', { name: 'My Tickets' })).toBeInTheDocument();
    expect(screen.getByText('player01')).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Results' })).not.toBeInTheDocument();
  });

  it('shows a manager the results and prizes links', () => {
    asManager();
    withProviders(<AccountMenu />, '/games/menu', '/games/menu');
    expect(screen.getByRole('link', { name: 'Results' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Prizes' })).toBeInTheDocument();
  });

  it('logs out and goes to the login page', async () => {
    asCustomer();
    withProviders(<AccountMenu />, '/games/menu', '/games/menu');
    await userEvent.click(screen.getByRole('button', { name: 'Log out' }));
    expect(await screen.findByText('login page')).toBeInTheDocument();
    expect(useAuthStore.getState().accessToken).toBeNull();
  });
});

describe('HistoryPage', () => {
  it('invites a customer with no tickets to buy one', async () => {
    withProviders(<HistoryPage />, '/history', '/history');
    expect(await screen.findByText('No tickets yet.')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Buy your first ticket' })).toHaveAttribute('href', '/games');
  });

  it('says so when the history cannot be loaded', async () => {
    api.getMyTickets.mockRejectedValue(failure(500));
    withProviders(<HistoryPage />, '/history', '/history');
    expect(await screen.findByText('Failed to load ticket history.')).toBeInTheDocument();
  });
});

describe('TicketDetailPage', () => {
  it('labels a boxed pick', async () => {
    api.getTicket.mockResolvedValue(ticket());
    withProviders(<TicketDetailPage />, '/tickets/41', '/tickets/:id');
    expect(await screen.findByText('Boxed')).toHaveClass('bg-purple-100');
  });
});

describe('LoginPage', () => {
  it('asks for both fields before calling the service', async () => {
    withProviders(<LoginPage />, '/login-form', '/login-form');
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }));
    expect(await screen.findAllByText(/required/i)).toHaveLength(2);
    expect(api.login).not.toHaveBeenCalled();
  });

  it('treats a 400 like a wrong password', async () => {
    api.login.mockRejectedValue(failure(400));
    withProviders(<LoginPage />, '/login-form', '/login-form');
    await userEvent.type(screen.getByLabelText('Username'), 'player01');
    await userEvent.type(screen.getByLabelText('Password'), 'x');
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Wrong username or password.');
  });

  it('asks to retry when the service fails or cannot be reached', async () => {
    api.login.mockRejectedValueOnce(failure(503)).mockRejectedValueOnce(new Error('Network Error'));
    withProviders(<LoginPage />, '/login-form', '/login-form');
    await userEvent.type(screen.getByLabelText('Username'), 'player01');
    await userEvent.type(screen.getByLabelText('Password'), 'x');
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Login failed; please try again.');
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }));
    await waitFor(() => expect(api.login).toHaveBeenCalledTimes(2));
    expect(screen.getByRole('alert')).toHaveTextContent('Login failed; please try again.');
  });

  it('logs in with the defaults when the service sends no user type or permissions', async () => {
    api.login.mockResolvedValue({ accessToken: 'a', refreshToken: 'r', loginName: 'player01', roles: ['CustomerWeb'] });
    withProviders(<LoginPage />, '/login-form', '/login-form');
    await userEvent.type(screen.getByLabelText('Username'), 'player01');
    await userEvent.type(screen.getByLabelText('Password'), 'x');
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }));
    expect(await screen.findByText('games page')).toBeInTheDocument();
    expect(useAuthStore.getState()).toMatchObject({ userType: null, permissions: [] });
  });
});

describe('PrizesPage', () => {
  it('shows a generic error when the service gives no reason', async () => {
    api.getPrizes.mockResolvedValue([{
      id: 1, name: 'Pick 3', gameType: 'Pick3', isActive: true, straightPrizeMultiplier: 500, boxedPrizeMultiplier: 80,
      prizesUpdatedAt: null, prizesUpdatedBy: null,
    }]);
    api.updatePrizes.mockRejectedValue(failure(500, ''));
    asManager();
    withProviders(<PrizesPage />, '/prizes', '/prizes');
    const straight = await screen.findByLabelText(/straight/i);
    await userEvent.clear(straight);
    await userEvent.type(straight, '600');
    await userEvent.click(screen.getByRole('button', { name: /save/i }));
    expect(await screen.findByText('The request failed; please retry.')).toBeInTheDocument();
  });
});

describe('PickPage lines', () => {
  const drawings = [{
    id: 1, lotteryGameId: 2, gameName: 'Pick 4', name: 'Evening', drawingDate: '2026-12-05T22:00:00',
    timeZoneId: 'UTC', minutesToDraw: 5,
  }];

  it('has a fourth digit for Pick 4, adds and removes lines, and sends every line', async () => {
    api.getDrawings.mockResolvedValue(drawings);
    api.purchaseTicket.mockResolvedValue(ticket({ id: 77, total: 3 }));
    withProviders(<PickPage />, '/games/2/pick', '/games/:gameId/pick');

    expect(await screen.findByRole('heading', { name: 'Pick 4' })).toBeInTheDocument();
    const digitsPerLine = () => screen.getAllByRole('spinbutton').length;
    expect(digitsPerLine()).toBe(5); // four digits and the amount
    expect(screen.queryByRole('button', { name: 'Remove' })).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: '+ Add Line' }));
    await userEvent.click(screen.getByRole('button', { name: '+ Add Line' }));
    expect(digitsPerLine()).toBe(15);
    await userEvent.click(screen.getAllByRole('button', { name: 'Remove' })[0]);
    expect(digitsPerLine()).toBe(10);

    await userEvent.click(screen.getByRole('button', { name: /purchase/i }));
    await waitFor(() => expect(api.purchaseTicket).toHaveBeenCalled());
    expect(api.purchaseTicket.mock.calls[0][0].picks).toHaveLength(2);
    expect(await screen.findByText('Ticket #77 purchased! Total: $3.00')).toBeInTheDocument();
  });

  it('refuses a digit outside 0-9: the browser blocks the click, and the schema any other submit', async () => {
    api.getDrawings.mockResolvedValue(drawings);
    const { container } = withProviders(<PickPage />, '/games/2/pick', '/games/:gameId/pick');
    await screen.findByRole('heading', { name: 'Pick 4' });
    const firstDigit = screen.getAllByRole('spinbutton')[0];
    await userEvent.clear(firstDigit);
    await userEvent.type(firstDigit, '12');

    await userEvent.click(screen.getByRole('button', { name: /purchase/i }));
    expect((firstDigit as HTMLInputElement).validity.rangeOverflow).toBe(true);

    fireEvent.submit(container.querySelector('form')!);
    expect(await screen.findByText('Please fill in all pick numbers.')).toBeInTheDocument();
    expect(api.purchaseTicket).not.toHaveBeenCalled();
  });
});
