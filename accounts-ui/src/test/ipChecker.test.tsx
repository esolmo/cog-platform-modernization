import { describe, it, expect, vi, beforeEach } from 'vitest';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import * as accounts from '../api/accountsApi';
import IpCheckerPage from '../pages/reports/IpCheckerPage';
import { ipDays, looksLikeIp } from '../lib/ipChecker';
import type { IpReport } from '../types/accounts';
import { httpError, makeAgent, makeCustomer, renderAt, signIn } from './helpers';

vi.mock('../api/accountsApi');
const mocked = vi.mocked(accounts);

const player = (customerId: number, loginName: string, agentLoginName = 'DEMOAG1', logins = 1) => ({
  customerId, loginName, agentId: 2, agentLoginName, logins, firstAt: '2026-12-07T15:00:00Z', lastAt: '2026-12-09T15:00:00Z',
});

const REPORT: IpReport = {
  days: 7, since: '2026-12-02T12:00:00Z',
  addresses: [
    { ipAddress: '10.0.0.3', firstAt: '2026-12-05T15:00:00Z', lastAt: '2026-12-09T15:00:00Z', players: [player(11, 'amy', 'DEMOAG1', 3), player(12, 'bob'), player(13, 'cal', 'DEMOAG2')] },
    { ipAddress: '10.0.0.1', firstAt: '2026-12-04T15:00:00Z', lastAt: '2026-12-08T15:00:00Z', players: [player(11, 'amy'), player(13, 'cal', 'DEMOAG2')] },
  ],
};

const HIERARCHY = {
  id: 1, loginName: 'master01', agentType: 'Master', level: 0,
  children: [{ id: 2, loginName: 'DEMOAG1', agentType: 'Agent', level: 1, children: [] }],
};

const renderPage = (at = '/reports/ip-checker') => renderAt(<IpCheckerPage />, { path: '/reports/ip-checker', at });

beforeEach(() => {
  vi.resetAllMocks();
  signIn({ roles: ['MasterAgent'], loginName: 'master01', agentId: 1 });
  mocked.getIpReport.mockResolvedValue(REPORT);
  mocked.getAgentHierarchy.mockResolvedValue(HIERARCHY);
});

describe('IpCheckerPage', () => {
  it('shows the addresses two or more players shared, with who and how often', async () => {
    renderPage();

    const shared = await screen.findByRole('region', { name: '10.0.0.3' });
    expect(mocked.getIpReport).toHaveBeenCalledWith(1, { days: 7, customerId: undefined, ipAddress: undefined });
    expect(screen.getByTestId('ip-heading')).toHaveTextContent('Addresses two or more players shared');
    expect(within(shared).getByText('3 players')).toBeInTheDocument();
    const amy = within(shared).getAllByTestId('ip-player')[0]!;
    expect(within(amy).getAllByRole('cell').slice(0, 3).map((c) => c.textContent)).toEqual(['amy', 'DEMOAG1', '3']);
    expect(screen.getByRole('region', { name: '10.0.0.1' })).toBeInTheDocument();
    expect(screen.getByText(/not proof of anything wrong/)).toBeInTheDocument();
  });

  it("follows a player to every address it used, and an address to its players", async () => {
    const user = userEvent.setup();
    renderPage('/reports/ip-checker?days=14');
    const shared = await screen.findByRole('region', { name: '10.0.0.3' });

    await user.click(within(shared).getByRole('button', { name: 'bob' }));
    expect(screen.getByTestId('location')).toHaveTextContent('/reports/ip-checker?days=14&player=12');
    await waitFor(() => expect(mocked.getIpReport).toHaveBeenLastCalledWith(1, { days: 14, customerId: 12, ipAddress: undefined }));
    expect(await screen.findByTestId('ip-heading')).toHaveTextContent('Addresses bob signed in from');

    await user.click(screen.getByRole('button', { name: '10.0.0.1' }));
    expect(screen.getByTestId('location')).toHaveTextContent('/reports/ip-checker?days=14&ip=10.0.0.1');
    await waitFor(() => expect(mocked.getIpReport).toHaveBeenLastCalledWith(1, { days: 14, customerId: undefined, ipAddress: '10.0.0.1' }));
    expect(await screen.findByTestId('ip-heading')).toHaveTextContent('Players who signed in from 10.0.0.1');

    await user.click(screen.getByRole('button', { name: 'Show shared addresses' }));
    expect(screen.getByTestId('location')).toHaveTextContent(/\?days=14$/);
  });

  it('searches by login or by address', async () => {
    const user = userEvent.setup();
    mocked.getCustomerByLogin.mockResolvedValueOnce(makeCustomer({ id: 13, loginName: 'cal' }))
      .mockRejectedValueOnce(httpError(404, { title: 'Customer not found.' }));
    renderPage();
    await screen.findByRole('region', { name: '10.0.0.3' });
    const box = screen.getByRole('textbox', { name: 'Player or IP address' });

    await user.type(box, ' cal ');
    await user.click(screen.getByRole('button', { name: 'Search' }));
    expect(mocked.getCustomerByLogin).toHaveBeenCalledWith('cal');
    expect(screen.getByTestId('location')).toHaveTextContent('?player=13');

    await user.clear(box);
    await user.type(box, '192.168.1.20{Enter}');
    expect(screen.getByTestId('location')).toHaveTextContent('?ip=192.168.1.20');

    await user.clear(box);
    await user.type(box, 'nobody{Enter}');
    expect(await screen.findByText('Customer not found.')).toBeInTheDocument();

    await user.clear(box);
    await user.click(screen.getByRole('button', { name: 'Search' }));
    expect(mocked.getCustomerByLogin).toHaveBeenCalledTimes(2);
  });

  it('changes the period and the agent', async () => {
    const user = userEvent.setup();
    renderPage('/reports/ip-checker?player=11');
    await screen.findByRole('region', { name: '10.0.0.3' });

    await user.selectOptions(screen.getByRole('combobox', { name: 'Period' }), 'Last 4 weeks');
    await user.selectOptions(await screen.findByRole('combobox', { name: 'Agent' }), 'DEMOAG1');
    expect(screen.getByTestId('location')).toHaveTextContent('?days=28&agent=2');
    await waitFor(() => expect(mocked.getIpReport).toHaveBeenLastCalledWith(2, { days: 28, customerId: undefined, ipAddress: undefined }));
    await user.selectOptions(screen.getByRole('combobox', { name: 'Period' }), 'Last 7 days');
    expect(screen.getByTestId('location')).toHaveTextContent(/\?agent=2$/);
  });

  it('says when nothing was found, or the report cannot be loaded', async () => {
    mocked.getIpReport.mockResolvedValueOnce({ ...REPORT, addresses: [] });
    const { unmount } = renderPage('/reports/ip-checker?player=77');
    expect(await screen.findByText('Nothing found in this period.')).toBeInTheDocument();
    expect(screen.getByTestId('ip-heading')).toHaveTextContent('Addresses Player #77 signed in from');
    unmount();

    mocked.getIpReport.mockRejectedValue(httpError(503, { title: 'Sign-in history is unavailable; try again shortly.' }));
    renderPage();
    expect(await screen.findByRole('alert')).toHaveTextContent('Sign-in history is unavailable; try again shortly.');
  });

  it('asks staff to choose an agent first', async () => {
    const user = userEvent.setup();
    signIn({ roles: ['Admin'], userType: 'Employee', permissions: ['Accounts.Read'], agentId: null });
    mocked.listAgents.mockResolvedValue([makeAgent({ id: 2, loginName: 'DEMOAG1' }), makeAgent({ id: 5, loginName: 'DEMOAG5' })]);
    renderPage();

    expect(screen.getByText('Choose an agent to check its players.')).toBeInTheDocument();
    expect(mocked.getIpReport).not.toHaveBeenCalled();
    await user.selectOptions(await screen.findByRole('combobox', { name: 'Agent' }), 'DEMOAG5');
    await waitFor(() => expect(mocked.getIpReport).toHaveBeenCalledWith(5, expect.anything()));
  });
});

describe('ipChecker helpers', () => {
  it('reads only the report periods', () => {
    expect(ipDays('28')).toBe(28);
    expect(ipDays('3')).toBe(7);
    expect(ipDays(null)).toBe(7);
  });

  it('tells addresses from logins', () => {
    expect(looksLikeIp('10.0.0.1')).toBe(true);
    expect(looksLikeIp(' 2001:db8::1 ')).toBe(true);
    expect(looksLikeIp('::ffff:10.0.0.1')).toBe(true);
    expect(looksLikeIp('300.1.1.1')).toBe(false);
    expect(looksLikeIp('DEMO101')).toBe(false);
    expect(looksLikeIp('cafe')).toBe(false);
  });
});
