import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { AxiosError, AxiosHeaders } from 'axios';
import * as lotteryApiModule from '../api/lottery';
import type { DrawingResult } from '../api/lottery';
import LoginPage from '../pages/LoginPage';
import ResultsPage from '../pages/ResultsPage';
import { RequireAuth } from '../components/RequireAuth';
import { canManageResults, useAuthStore } from '../stores/authStore';

vi.mock('../api/lottery', () => ({
  lotteryApi: {
    login: vi.fn(),
    getRecentResults: vi.fn(),
    postResult: vi.fn(),
    gradeDrawing: vi.fn(),
    correctResult: vi.fn(),
  },
}));
const api = vi.mocked(lotteryApiModule.lotteryApi);

function renderAt(path: string, state?: unknown) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <MemoryRouter initialEntries={[{ pathname: path, state }]}>
        <Routes>
          <Route path="/login" element={<LoginPage />} />
          <Route element={<RequireAuth />}>
            <Route path="/games" element={<p>games page</p>} />
            <Route path="/history" element={<p>history page</p>} />
            <Route element={<RequireAuth resultManager />}>
              <Route path="/results" element={<ResultsPage />} />
            </Route>
          </Route>
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

function apiFailure(status: number, error: string) {
  return new AxiosError('failed', String(status), undefined, undefined, {
    status, statusText: '', headers: {}, config: { headers: new AxiosHeaders() }, data: { error },
  });
}

function drawing(overrides: Partial<DrawingResult> = {}): DrawingResult {
  return {
    id: 5, gameName: 'Pick 3', gameType: 'Pick3', name: 'Midday', drawingDate: '2026-06-01T16:00:00Z',
    winningNumbers: null, resultPostedAt: null, resultPostedBy: null, ticketCount: 4, pendingTicketCount: 4,
    resultVersion: 0, corrections: [],
    ...overrides,
  };
}

beforeEach(() => {
  vi.clearAllMocks();
  useAuthStore.getState().logout();
});

describe('login', () => {
  it('sends an anonymous visitor to the login page', () => {
    renderAt('/history');
    expect(screen.getByRole('heading', { name: 'COG Lottery' })).toBeInTheDocument();
  });

  it('logs in and returns to the page that was asked for', async () => {
    api.login.mockResolvedValue({ accessToken: 'a', refreshToken: 'r', loginName: 'seedcust1', roles: ['CustomerWeb'] });
    renderAt('/login', { from: '/history' });

    await userEvent.type(screen.getByLabelText('Username'), 'seedcust1');
    await userEvent.type(screen.getByLabelText('Password'), 'secret');
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(await screen.findByText('history page')).toBeInTheDocument();
    expect(api.login).toHaveBeenCalledWith('seedcust1', 'secret');
    expect(useAuthStore.getState()).toMatchObject({ accessToken: 'a', loginName: 'seedcust1', roles: ['CustomerWeb'] });
  });

  it('never follows a return path to another site', async () => {
    api.login.mockResolvedValue({ accessToken: 'a', refreshToken: 'r', loginName: 'x', roles: [] });
    renderAt('/login', { from: '//evil.example/steal' });

    await userEvent.type(screen.getByLabelText('Username'), 'x');
    await userEvent.type(screen.getByLabelText('Password'), 'y');
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(await screen.findByText('games page')).toBeInTheDocument();
  });

  it('says so when the password is wrong', async () => {
    api.login.mockRejectedValue(apiFailure(401, 'Invalid credentials'));
    renderAt('/login');

    await userEvent.type(screen.getByLabelText('Username'), 'x');
    await userEvent.type(screen.getByLabelText('Password'), 'bad');
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Wrong username or password.');
    expect(useAuthStore.getState().accessToken).toBeNull();
  });
});

describe('result corrections', () => {
  const posted = () => drawing({ winningNumbers: '123', resultVersion: 1, resultPostedBy: 'lotterymgr1', pendingTicketCount: 0 });

  it('are offered to an Admin only', async () => {
    useAuthStore.getState().login('a', 'r', 'lotterymgr1', ['LotteryManager']);
    api.getRecentResults.mockResolvedValue([posted()]);
    renderAt('/results');

    expect(await screen.findByTestId('posted-result')).toHaveTextContent('1-2-3');
    expect(screen.queryByRole('button', { name: 'Correct result' })).not.toBeInTheDocument();
  });

  it('need new digits and a reason, then show what was re-graded', async () => {
    useAuthStore.getState().login('a', 'r', 'admin', ['Admin']);
    api.getRecentResults.mockResolvedValue([posted()]);
    api.correctResult.mockResolvedValue({
      drawingId: 5, winningNumbers: '456', ticketsGraded: 0, winners: 0, totalPaid: 0, ticketsAwaitingPayout: 0,
      resultVersion: 2, ticketsRegraded: 2, netAdjustment: -50, ticketsAwaitingAdjustment: 1, ticketsRemaining: 0,
    });
    renderAt('/results');

    await userEvent.click(await screen.findByRole('button', { name: 'Correct result' }));
    const submit = screen.getByRole('button', { name: 'Correct and re-grade' });
    await userEvent.type(screen.getByLabelText('Correct numbers (3 digits)'), '123');
    await userEvent.type(screen.getByLabelText('Reason'), 'typo');
    expect(submit).toBeDisabled();   // the same digits as posted

    await userEvent.clear(screen.getByLabelText('Correct numbers (3 digits)'));
    await userEvent.type(screen.getByLabelText('Correct numbers (3 digits)'), '456');
    await userEvent.click(submit);

    expect(await screen.findByRole('status')).toHaveTextContent(
      '0 tickets graded, 0 winners paid $0.00; 2 re-graded, net -$50.00; 1 awaiting adjustment. Grade again later.');
    expect(api.correctResult).toHaveBeenCalledWith(5, '456', 'typo');
  });

  it('are listed under the result', async () => {
    useAuthStore.getState().login('a', 'r', 'lotterymgr1', ['LotteryManager']);
    api.getRecentResults.mockResolvedValue([{
      ...posted(), winningNumbers: '456', resultVersion: 2,
      corrections: [{ resultVersion: 2, previousNumbers: '123', newNumbers: '456', reason: 'typo', correctedBy: 'admin', correctedAt: '2026-06-01T17:00:00Z' }],
    }]);
    renderAt('/results');

    expect(await screen.findByRole('list', { name: 'Corrections' })).toHaveTextContent(/Corrected from 123 to 456 by admin .*: typo/);
  });
});

describe('results screen', () => {
  it('is only for Admin and LotteryManager', () => {
    expect(canManageResults(['LotteryManager'])).toBe(true);
    expect(canManageResults(['Admin'])).toBe(true);
    expect(canManageResults(['CustomerWeb', 'LinesManager'])).toBe(false);
    // Staff by the Lottery.Manage permission (SuperAdmin), never an agent or customer login.
    expect(canManageResults(['SuperAdmin'], 'Employee', ['Lottery.Manage'])).toBe(true);
    expect(canManageResults(['Supervisor'], 'Employee', ['Reports.View'])).toBe(false);
    expect(canManageResults(['Agent'], 'Employee', ['Lottery.Manage'])).toBe(false);
    expect(canManageResults(['SuperAdmin'], 'Agent', ['Lottery.Manage'])).toBe(false);

    useAuthStore.getState().login('a', 'r', 'seedcust1', ['CustomerWeb']);
    renderAt('/results');
    expect(screen.getByText('games page')).toBeInTheDocument();
    expect(api.getRecentResults).not.toHaveBeenCalled();
  });

  it('opens for a super admin by its Lottery.Manage permission', async () => {
    useAuthStore.getState().login('a', 'r', 'superadmin1', ['SuperAdmin'], 'Employee', ['Lottery.Manage']);
    api.getRecentResults.mockResolvedValue([]);
    renderAt('/results');

    await waitFor(() => expect(api.getRecentResults).toHaveBeenCalled());
  });

  it('posts a result only after it is confirmed, then shows the grading', async () => {
    useAuthStore.getState().login('a', 'r', 'lotterymgr1', ['LotteryManager']);
    api.getRecentResults.mockResolvedValue([drawing()]);
    api.postResult.mockResolvedValue({ drawingId: 5, winningNumbers: '123', ticketsGraded: 4, winners: 1, totalPaid: 100, ticketsAwaitingPayout: 0, resultVersion: 1, ticketsRegraded: 0, netAdjustment: 0, ticketsAwaitingAdjustment: 0, ticketsRemaining: 0 });
    renderAt('/results');

    const input = await screen.findByLabelText('Winning numbers (3 digits)');
    await userEvent.type(input, '1a23');
    expect(input).toHaveValue('123');
    await userEvent.click(screen.getByRole('button', { name: 'Post result' }));

    expect(api.postResult).not.toHaveBeenCalled();
    expect(screen.getByRole('group', { name: 'Confirm result' })).toHaveTextContent('1-2-3');
    await userEvent.click(screen.getByRole('button', { name: 'Confirm and grade' }));

    expect(await screen.findByRole('status')).toHaveTextContent('4 tickets graded, 1 winner paid $100.00.');
    expect(api.postResult).toHaveBeenCalledWith(5, '123');
  });

  it('says when the rest of a large drawing is graded in the background', async () => {
    useAuthStore.getState().login('a', 'r', 'lotterymgr1', ['LotteryManager']);
    api.getRecentResults.mockResolvedValue([drawing()]);
    api.postResult.mockResolvedValue({
      drawingId: 5, winningNumbers: '123', ticketsGraded: 2000, winners: 3, totalPaid: 300, ticketsAwaitingPayout: 0,
      resultVersion: 1, ticketsRegraded: 0, netAdjustment: 0, ticketsAwaitingAdjustment: 0, ticketsRemaining: 750,
    });
    renderAt('/results');

    await userEvent.type(await screen.findByLabelText('Winning numbers (3 digits)'), '123');
    await userEvent.click(screen.getByRole('button', { name: 'Post result' }));
    await userEvent.click(screen.getByRole('button', { name: 'Confirm and grade' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      '2000 tickets graded, 3 winners paid $300.00; 750 more being graded in the background.');
  });

  it('cannot post fewer digits than the game draws', async () => {
    useAuthStore.getState().login('a', 'r', 'lotterymgr1', ['LotteryManager']);
    api.getRecentResults.mockResolvedValue([drawing({ gameType: 'Pick4', gameName: 'Pick 4' })]);
    renderAt('/results');

    await userEvent.type(await screen.findByLabelText('Winning numbers (4 digits)'), '123');
    expect(screen.getByRole('button', { name: 'Post result' })).toBeDisabled();
  });

  it('shows a posted result, re-grades pending tickets, and reports server refusals', async () => {
    useAuthStore.getState().login('a', 'r', 'admin', ['Admin']);
    api.getRecentResults.mockResolvedValue([
      drawing({ winningNumbers: '907', resultPostedBy: 'lotterymgr1', resultPostedAt: '2026-06-01T16:05:00Z', pendingTicketCount: 1 }),
    ]);
    api.gradeDrawing.mockRejectedValue(apiFailure(503, 'accounts-service is unavailable'));
    renderAt('/results');

    expect(await screen.findByTestId('posted-result')).toHaveTextContent('9-0-7');
    expect(screen.getByText(/posted by lotterymgr1/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Grade again' }));

    await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent('accounts-service is unavailable'));
  });
});
