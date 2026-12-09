import { describe, it, expect, vi, beforeEach } from 'vitest';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import * as betting from '../api/bettingApi';
import * as accounts from '../api/accountsApi';
import WeeklyFiguresPage from '../pages/reports/WeeklyFiguresPage';
import { weekAt, weekLabel } from '../lib/weeks';
import type { WeeklyFigures, SettledWager } from '../types/reports';
import { httpError, makeAgent, paged, renderAt, signIn } from './helpers';

vi.mock('../api/bettingApi');
vi.mock('../api/accountsApi');
const mockedBetting = vi.mocked(betting);
const mockedAccounts = vi.mocked(accounts);

const DAYS = ['2026-12-07', '2026-12-08', '2026-12-09', '2026-12-10', '2026-12-11', '2026-12-12', '2026-12-13'];

const REPORT: WeeklyFigures = {
  from: '2026-12-07T05:00:00Z', to: '2026-12-14T05:00:00Z', timeZone: 'America/New_York', days: DAYS,
  players: [
    { customerId: 11, loginName: 'amy', agentId: 2, days: [50, 0, 0, 0, 0, 0, -20], total: 30, settledCount: 3, pendingRisk: 40, pendingCount: 2 },
    { customerId: 12, loginName: 'bob', agentId: 2, days: [0, 0, -10, 0, 0, 0, 0], total: -10, settledCount: 1, pendingRisk: 0, pendingCount: 0 },
    { customerId: 13, loginName: 'cal', agentId: 3, days: [0, 14, 0, 0, 0, 0, 0], total: 14, settledCount: 1, pendingRisk: 0, pendingCount: 0 },
  ],
  dayTotals: [50, 14, -10, 0, 0, 0, -20], total: 34, pendingRisk: 40,
};

const HIERARCHY = {
  id: 1, loginName: 'master01', agentType: 'Master', level: 0,
  children: [
    { id: 2, loginName: 'DEMOAG1', agentType: 'Agent', level: 1, children: [] },
    { id: 3, loginName: 'DEMOAG2', agentType: 'Agent', level: 1, children: [] },
  ],
};

function wager(overrides: Partial<SettledWager> = {}): SettledWager {
  return {
    id: 7, wagerType: 'Straight', status: 'Won', riskAmount: 110, winAmount: 100, actualPayout: 210, ticketNumber: null,
    gradedAt: '2026-12-08T03:00:00Z',
    items: [{ id: 1, homeTeam: 'Bills', awayTeam: 'Dolphins', periodDescription: 'Game', itemType: 'Spread', side: 'Home', lineAtTimeOfWager: -110, pointsAtTimeOfWager: -3 }],
    ...overrides,
  };
}

const renderPage = (at = '/reports/weekly-figures') => renderAt(<WeeklyFiguresPage />, { path: '/reports/weekly-figures', at });

beforeEach(() => {
  vi.resetAllMocks();
  signIn({ roles: ['MasterAgent'], loginName: 'master01', agentId: 1 });
  mockedBetting.getWeeklyFigures.mockResolvedValue(REPORT);
  mockedAccounts.getAgentHierarchy.mockResolvedValue(HIERARCHY);
});

describe('WeeklyFiguresPage', () => {
  it("asks for this week's figures in the user's zone and shows each player's days, grouped by agent", async () => {
    renderPage();

    const amy = (await screen.findAllByTestId('player-row'))[0]!;
    const week = weekAt(0);
    expect(mockedBetting.getWeeklyFigures).toHaveBeenCalledWith({
      from: week.start, to: week.end, timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone, agentId: undefined,
    });
    expect(screen.getByTestId('week-label')).toHaveTextContent(weekLabel(week));
    expect(within(amy).getAllByRole('cell').map((cell) => cell.textContent)).toEqual([
      '$50.00', '0', '0', '0', '0', '0', '-$20.00', '$30.00', '$40.00 (2)',
    ]);
    expect(within(screen.getByRole('rowgroup', { name: 'DEMOAG1' })).getAllByTestId('player-row')).toHaveLength(2);
    expect(within(screen.getByRole('rowgroup', { name: 'DEMOAG2' })).getByText('cal')).toBeInTheDocument();
    expect(screen.getAllByTestId('agent-subtotal')[0]).toHaveTextContent('DEMOAG1 total$50.000-$10.00000-$20.00$20.00$40.00');
    expect(screen.getByTestId('totals-row')).toHaveTextContent('Total$50.00$14.00-$10.00000-$20.00$34.00$40.00');
    expect(screen.getByTestId('summary-Players')).toHaveTextContent('3');
    expect(mockedAccounts.getAgentHierarchy).toHaveBeenCalledWith(1);
  });

  it('shows the bets behind a day when it is picked, and hides them again', async () => {
    mockedBetting.getSettledWagers.mockResolvedValue(paged([
      wager(),
      wager({ id: 8, status: 'Lost', riskAmount: 50, actualPayout: null, ticketNumber: 'T-8' }),
    ]));
    renderPage();

    await userEvent.click(await screen.findByRole('button', { name: 'amy Monday: $50.00' }));

    const panel = await screen.findByRole('region', { name: 'amy bets' });
    expect(within(panel).getByText('amy · Monday, December 7')).toBeInTheDocument();
    expect(mockedBetting.getSettledWagers).toHaveBeenCalledWith(11, new Date(2026, 11, 7), new Date(2026, 11, 8));
    const rows = await within(panel).findAllByTestId('day-wager');
    expect(rows[0]).toHaveTextContent('Straight #7 · Won');
    expect(rows[0]).toHaveTextContent('Bills -3 (-110)');
    expect(rows[1]).toHaveTextContent('Straight #T-8 · Lost');
    expect(within(panel).getByTestId('day-total')).toHaveTextContent('$50.00');

    expect(within(panel).queryByTestId('day-wagers-cut')).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'amy Monday: $50.00' }));
    expect(screen.queryByRole('region', { name: 'amy bets' })).not.toBeInTheDocument();
  });

  it('says when a day has more bets than it lists', async () => {
    mockedBetting.getSettledWagers.mockResolvedValue(paged([wager()], { totalCount: 250 }));
    renderPage();

    await userEvent.click(await screen.findByRole('button', { name: 'amy Monday: $50.00' }));

    expect(await screen.findByTestId('day-wagers-cut')).toHaveTextContent('Showing the latest 1 of 250 bets');
  });

  it('says when a day has no graded bets, or they cannot be loaded', async () => {
    mockedBetting.getSettledWagers.mockResolvedValueOnce(paged([])).mockRejectedValueOnce(httpError(503, { title: 'Accounts are unavailable; try again shortly.' }));
    renderPage();

    await userEvent.click(await screen.findByRole('button', { name: 'bob Tuesday: $0.00' }));
    expect(await screen.findByText('No bets were graded that day.')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Close' }));

    await userEvent.click(screen.getByRole('button', { name: 'bob Wednesday: -$10.00' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Accounts are unavailable; try again shortly.');
  });

  it('goes back a week and forward again, keeping it in the address', async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findAllByTestId('player-row');
    expect(screen.getByRole('button', { name: 'Next ›' })).toBeDisabled();

    await user.click(screen.getByRole('button', { name: '‹ Previous' }));

    expect(screen.getByTestId('location')).toHaveTextContent('/reports/weekly-figures?week=-1');
    await waitFor(() => expect(mockedBetting.getWeeklyFigures).toHaveBeenLastCalledWith(expect.objectContaining({ from: weekAt(-1).start })));
    expect(screen.getByTestId('week-label')).toHaveTextContent(weekLabel(weekAt(-1)));

    await user.click(screen.getByRole('button', { name: 'Next ›' }));
    expect(screen.getByTestId('location')).toHaveTextContent(/^\/reports\/weekly-figures$/);
  });

  it('goes back to this week from an earlier one', async () => {
    renderPage('/reports/weekly-figures?week=-3');
    await screen.findAllByTestId('player-row');

    await userEvent.click(screen.getByRole('button', { name: 'This week' }));

    expect(screen.getByTestId('location')).toHaveTextContent(/^\/reports\/weekly-figures$/);
  });

  it('never asks for a week in the future, nor for an agent the address does not name', async () => {
    renderPage('/reports/weekly-figures?week=2&agent=abc');

    await screen.findAllByTestId('player-row');
    expect(mockedBetting.getWeeklyFigures).toHaveBeenCalledWith(expect.objectContaining({ from: weekAt(0).start, agentId: undefined }));
  });

  it("narrows the figures to one of the agent's agents", async () => {
    renderPage();
    await screen.findAllByTestId('player-row');

    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Agent' }), '3');

    expect(screen.getByTestId('location')).toHaveTextContent('?agent=3');
    await waitFor(() => expect(mockedBetting.getWeeklyFigures).toHaveBeenLastCalledWith(expect.objectContaining({ agentId: 3 })));
    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Agent' }), '');
    expect(screen.getByTestId('location')).toHaveTextContent(/^\/reports\/weekly-figures$/);
  });

  it('names agents from the agent list for staff, and by number when the names cannot be read', async () => {
    signIn({ roles: ['ReadOnly'], userType: 'Employee', agentId: null, permissions: ['Agents.Read'] });
    mockedAccounts.listAgents.mockRejectedValue(httpError(403));
    renderPage();

    expect(await screen.findByRole('rowgroup', { name: 'Agent #2' })).toBeInTheDocument();
    expect(mockedAccounts.listAgents).toHaveBeenCalled();
    expect(screen.queryByRole('combobox', { name: 'Agent' })).not.toBeInTheDocument();
  });

  it('lists every agent to staff who can read them', async () => {
    signIn({ roles: ['Admin'], userType: 'Employee', agentId: null });
    mockedAccounts.listAgents.mockResolvedValue([makeAgent({ id: 2, loginName: 'DEMOAG1' }), makeAgent({ id: 3, loginName: 'DEMOAG2' })]);
    renderPage();

    expect(await screen.findByRole('rowgroup', { name: 'DEMOAG2' })).toBeInTheDocument();
    expect(screen.getByRole('option', { name: 'All agents' })).toBeInTheDocument();
  });

  it('shows one agent without subtotals', async () => {
    mockedBetting.getWeeklyFigures.mockResolvedValue({ ...REPORT, players: REPORT.players.slice(0, 2) });
    renderPage();

    await screen.findAllByTestId('player-row');
    expect(screen.queryByTestId('agent-subtotal')).not.toBeInTheDocument();
  });

  it('says when nothing was graded or open, and why the figures could not be loaded', async () => {
    mockedBetting.getWeeklyFigures.mockResolvedValueOnce({ ...REPORT, players: [], dayTotals: [0, 0, 0, 0, 0, 0, 0], total: 0, pendingRisk: 0 });
    const { unmount } = renderPage();
    expect(await screen.findByText('No bets were graded this week, and none are open.')).toBeInTheDocument();
    unmount();

    mockedBetting.getWeeklyFigures.mockRejectedValueOnce(httpError(403, { title: 'Weekly figures are for agents.' }));
    renderPage();
    expect(await screen.findByRole('alert')).toHaveTextContent('Weekly figures are for agents.');
  });
});
