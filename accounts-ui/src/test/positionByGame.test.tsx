import { describe, it, expect, vi, beforeEach } from 'vitest';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import * as betting from '../api/bettingApi';
import * as accounts from '../api/accountsApi';
import PositionByGamePage, { REFRESH_MS } from '../pages/reports/PositionByGamePage';
import type { Position, SidePosition } from '../types/reports';
import { httpError, makeAgent, renderAt, signIn } from './helpers';

vi.mock('../api/bettingApi');
vi.mock('../api/accountsApi');
const mockedBetting = vi.mocked(betting);
const mockedAccounts = vi.mocked(accounts);

const side = (overrides: Partial<SidePosition> & Pick<SidePosition, 'side'>): SidePosition => ({
  straightCount: 0, straightRisk: 0, straightToWin: 0, agentIfWins: 0, parlayLegs: 0, teaserLegs: 0, ifBetLegs: 0, ...overrides,
});

const POSITION: Position = {
  openBets: 6,
  totalRisk: 465,
  games: [
    {
      gameId: 1, sportName: 'Football', gameDate: '2026-12-12T23:00:00Z', rotationNumber: '101', homeTeam: 'Bills', awayTeam: 'Jets',
      status: 'Upcoming',
      periods: [
        {
          periodId: 101, description: 'Game', periodNumber: 0,
          markets: [
            {
              itemType: 'Spread',
              sides: [
                side({ side: 'Away', straightCount: 1, straightRisk: 55, straightToWin: 50, agentIfWins: 280 }),
                side({ side: 'Home', straightCount: 2, straightRisk: 330, straightToWin: 300, agentIfWins: -245, parlayLegs: 1 }),
              ],
            },
            { itemType: 'Total', sides: [side({ side: 'Over', teaserLegs: 1, ifBetLegs: 1 }), side({ side: 'Under' })] },
          ],
        },
        {
          periodId: 102, description: '1st Half', periodNumber: 1,
          markets: [{ itemType: 'TeamTotal', sides: [side({ side: 'Over' }), side({ side: 'Under', straightCount: 1, straightRisk: 20, straightToWin: 18, agentIfWins: -18 })] }],
        },
      ],
    },
    {
      gameId: 2, sportName: 'Basketball', gameDate: '2026-12-13T00:30:00Z', rotationNumber: null, homeTeam: 'Knicks', awayTeam: 'Heat',
      status: 'InProgress',
      periods: [{ periodId: 201, description: 'Game', periodNumber: 0, markets: [{ itemType: 'MoneyLine', sides: [side({ side: 'Away', parlayLegs: 1 }), side({ side: 'Home' })] }] }],
    },
  ],
};

const HIERARCHY = {
  id: 1, loginName: 'master01', agentType: 'Master', level: 0,
  children: [{ id: 2, loginName: 'DEMOAG1', agentType: 'Agent', level: 1, children: [] }],
};

const SPORTS = [
  { id: 1, name: 'Football', code: 'NFL', isActive: true, displayOrder: 1 },
  { id: 2, name: 'Basketball', code: 'NBA', isActive: true, displayOrder: 2 },
];

const renderPage = (at = '/reports/position-by-game') => renderAt(<PositionByGamePage />, { path: '/reports/position-by-game', at });

const rowText = (table: HTMLElement) =>
  within(table).getAllByRole('row').slice(1).map((row) => [...row.querySelectorAll('th, td')].map((c) => c.textContent).join('|'));

beforeEach(() => {
  vi.resetAllMocks();
  signIn({ roles: ['MasterAgent'], loginName: 'master01', agentId: 1 });
  mockedBetting.getPosition.mockResolvedValue(POSITION);
  mockedBetting.getSports.mockResolvedValue(SPORTS);
  mockedAccounts.getAgentHierarchy.mockResolvedValue(HIERARCHY);
});

describe('PositionByGamePage', () => {
  it('shows each game with its periods, markets and sides, and what the agent makes if each side wins', async () => {
    renderPage();

    const football = await screen.findByRole('region', { name: 'Jets @ Bills' });
    expect(mockedBetting.getPosition).toHaveBeenCalledWith({ agentId: undefined, sportTypeId: undefined });
    expect(within(football).getByText('#101')).toBeInTheDocument();
    expect(within(football).getByText(/Football ·/)).toBeInTheDocument();
    expect(rowText(within(football).getByRole('table', { name: 'Jets @ Bills, Game' }))).toEqual([
      'Spread|Jets|1|$55.00|$50.00|$280.00|||',
      'Bills|2|$330.00|$300.00|-$245.00|1||',
      'Total|Over||||$0.00||1|1',
      'Under||||$0.00|||',
    ]);
    expect(rowText(within(football).getByRole('table', { name: 'Jets @ Bills, 1st Half' }))).toEqual([
      'Team total|Over||||$0.00|||',
      'Under|1|$20.00|$18.00|-$18.00|||',
    ]);
    expect(screen.getByText('-$245.00')).toHaveClass('text-red-600');
    expect(screen.getByText('$280.00')).toHaveClass('text-green-700');

    const basketball = screen.getByRole('region', { name: 'Heat @ Knicks' });
    expect(within(basketball).getByText('InProgress')).toBeInTheDocument();
    expect(within(basketball).queryByText(/^#/)).not.toBeInTheDocument();
    expect(screen.getByTestId('games-count')).toHaveTextContent('2');
    expect(screen.getByTestId('open-bets')).toHaveTextContent('6');
    expect(screen.getByTestId('total-risk')).toHaveTextContent('$465.00');
  });

  it('filters by agent and sport, keeping both in the address', async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole('region', { name: 'Jets @ Bills' });

    await user.selectOptions(await screen.findByRole('combobox', { name: 'Agent' }), 'DEMOAG1');
    await user.selectOptions(screen.getByRole('combobox', { name: 'Sport' }), 'Basketball');

    await waitFor(() => expect(mockedBetting.getPosition).toHaveBeenLastCalledWith({ agentId: 2, sportTypeId: 2 }));
    expect(screen.getByTestId('location')).toHaveTextContent('/reports/position-by-game?agent=2&sport=2');

    await user.selectOptions(screen.getByRole('combobox', { name: 'Agent' }), 'All my agents');
    await user.selectOptions(screen.getByRole('combobox', { name: 'Sport' }), 'All sports');
    await waitFor(() => expect(mockedBetting.getPosition).toHaveBeenLastCalledWith({ agentId: undefined, sportTypeId: undefined }));
  });

  it('ignores filters in the address that are not ids', async () => {
    renderPage('/reports/position-by-game?agent=abc&sport=-3');

    await screen.findByRole('region', { name: 'Jets @ Bills' });
    expect(mockedBetting.getPosition).toHaveBeenCalledWith({ agentId: undefined, sportTypeId: undefined });
  });

  it('refreshes when asked, and on its own every minute', async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole('region', { name: 'Jets @ Bills' });

    await user.click(screen.getByRole('button', { name: 'Refresh' }));

    await waitFor(() => expect(mockedBetting.getPosition).toHaveBeenCalledTimes(2));
    expect(REFRESH_MS).toBe(60_000);
  });

  it('says when there are no open bets', async () => {
    mockedBetting.getPosition.mockResolvedValue({ games: [], openBets: 0, totalRisk: 0 });
    renderPage();

    expect(await screen.findByText('No open bets.')).toBeInTheDocument();
  });

  it('says why the position cannot be loaded', async () => {
    mockedBetting.getPosition.mockRejectedValue(httpError(403, { title: "You may not view this agent's reports." }));
    renderPage('/reports/position-by-game?agent=9');

    expect(await screen.findByRole('alert')).toHaveTextContent("You may not view this agent's reports.");
  });

  it('lists every agent to staff', async () => {
    signIn({ roles: ['Admin'], userType: 'Employee', permissions: ['Accounts.Read'], agentId: null });
    mockedAccounts.listAgents.mockResolvedValue([makeAgent({ id: 2, loginName: 'DEMOAG1' }), makeAgent({ id: 5, loginName: 'DEMOAG5' })]);
    renderPage();

    const agents = await screen.findByRole('combobox', { name: 'Agent' });
    expect(within(agents).getAllByRole('option').map((o) => o.textContent)).toEqual(['All agents', 'DEMOAG1', 'DEMOAG5']);
  });
});
