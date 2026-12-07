import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { screen, waitFor, within, fireEvent } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import * as api from '../api/accountsApi';
import AgentListPage from '../pages/AgentListPage';
import AgentDetailPage from '../pages/AgentDetailPage';
import SettlementPage from '../pages/SettlementPage';
import PositionPage from '../pages/PositionPage';
import BatchTransactionsPage from '../pages/BatchTransactionsPage';
import { useAuthStore } from '../stores/authStore';
import type { AgentDistribution, AgentFigures, AgentPosition, AgentPositionSummary } from '../types/accounts';
import { httpError, makeAgent, makeCustomer, paged, renderAt, signIn } from './helpers';

vi.mock('../api/accountsApi');
const mocked = vi.mocked(api);

const asMaster = () => signIn({ roles: ['MasterAgent'], loginName: 'master01', agentId: 1 });
const asAgentReader = () => signIn({ roles: ['ReadOnly'], userType: 'Employee', agentId: null, permissions: ['Agents.Read'] });

const AGENT = makeAgent();
const OTHER = makeAgent({ id: 4, loginName: 'agent04', name: undefined, parentLoginName: undefined, agentType: 'SubAgent' });
const RETIRED = makeAgent({ id: 5, loginName: 'agent05', isActive: false, agentType: 'Master' });

function distribution(overrides: Partial<AgentDistribution> = {}): AgentDistribution {
  return {
    id: 1, agentId: 3, agentLoginName: 'agent03', weekEnding: '2026-12-06', winAmount: 100, lossAmount: 300, netAmount: 200,
    casinoWinAmount: 0, casinoLossAmount: 0, casinoFeeAmount: 0, liveDealerWin: 0, liveDealerLoss: 0, liveDealerFee: 0,
    creditAdjustments: 0, debitAdjustments: 0, commissionType: 'WeeklyProfit', commissionRate: 50, commissionAmount: 100,
    previousMakeup: 0, newMakeup: 0, headCountFee: 0, activePlayerCount: 3, newBalance: 100, isConfirmed: false,
    calculatedAt: '2026-12-07T10:00:00Z', ...overrides,
  };
}

beforeEach(() => {
  vi.resetAllMocks();
  useAuthStore.getState().clearAuth();
  asMaster();
});

afterEach(() => {
  vi.restoreAllMocks();
});

describe('AgentListPage', () => {
  const render = () => renderAt(<AgentListPage />, { path: '/agents', at: '/agents' });

  it('lists active agents, and inactive ones on request', async () => {
    mocked.listAgents.mockResolvedValue([AGENT, OTHER, RETIRED]);
    render();

    expect(screen.getByText('Loading agents...')).toBeInTheDocument();
    expect(await screen.findByText('2 active agents')).toBeInTheDocument();
    expect(screen.queryByText('agent05')).not.toBeInTheDocument();
    expect(screen.getAllByText('Weekly Profit (50%)')).toHaveLength(2);

    await userEvent.click(screen.getByLabelText('Show inactive'));
    const retiredRow = screen.getByText('agent05').closest('tr')!;
    expect(within(retiredRow).getByText('Inactive')).toBeInTheDocument();
    expect(within(retiredRow).queryByRole('button', { name: 'Deactivate' })).not.toBeInTheDocument();
  });

  it('opens an agent from its row', async () => {
    mocked.listAgents.mockResolvedValue([AGENT]);
    render();
    await userEvent.click(await screen.findByText('agent03'));
    expect(screen.getByTestId('location')).toHaveTextContent('/agents/3');
  });

  it('says when there are no agents, and when they could not be loaded', async () => {
    mocked.listAgents.mockResolvedValueOnce([]);
    const { unmount } = render();
    expect(await screen.findByText('No agents found.')).toBeInTheDocument();
    unmount();

    mocked.listAgents.mockRejectedValueOnce(httpError(500));
    render();
    expect(await screen.findByRole('alert')).toHaveTextContent('Failed to load agents.');
  });

  it('creates an agent and shows its one-time password', async () => {
    mocked.listAgents.mockResolvedValue([AGENT]);
    mocked.createAgent.mockResolvedValue({ ...AGENT, id: 9, loginName: 'agent09', temporaryPassword: 'Tmp-123' } as never);
    render();

    await userEvent.click(await screen.findByRole('button', { name: '+ New Agent' }));
    await userEvent.type(screen.getByLabelText('Login Name *'), 'agent09');
    await userEvent.selectOptions(screen.getByLabelText('Parent Agent'), 'agent03');
    await userEvent.selectOptions(screen.getByLabelText('Commission Type *'), 'Split');
    await userEvent.click(screen.getByRole('button', { name: 'Create Agent' }));

    expect(await screen.findByText('Tmp-123')).toBeInTheDocument();
    expect(mocked.createAgent).toHaveBeenCalledWith(expect.objectContaining({
      loginName: 'agent09', parentAgentId: 3, commissionType: 'Split', agentType: 'Agent', createdBy: 'master01',
    }));
    await userEvent.click(screen.getByRole('button', { name: 'Done' }));
    expect(screen.queryByText('Tmp-123')).not.toBeInTheDocument();
  });

  it('creates a top-level agent without a parent, and says when no password came back', async () => {
    mocked.listAgents.mockResolvedValue([]);
    mocked.createAgent.mockResolvedValue({ ...AGENT, loginName: 'top01' } as never);
    render();

    await userEvent.click(await screen.findByRole('button', { name: '+ New Agent' }));
    await userEvent.type(screen.getByLabelText('Login Name *'), 'top01');
    await userEvent.click(screen.getByRole('button', { name: 'Create Agent' }));

    expect(await screen.findByText('— not available —')).toBeInTheDocument();
    expect(mocked.createAgent).toHaveBeenCalledWith(expect.objectContaining({ parentAgentId: undefined }));
  });

  it('validates a new agent and shows why one was refused', async () => {
    mocked.listAgents.mockResolvedValue([]);
    mocked.createAgent.mockRejectedValue(httpError(409, { title: "Login name 'dup' is already taken." }));
    render();

    await userEvent.click(await screen.findByRole('button', { name: '+ New Agent' }));
    await userEvent.clear(screen.getByLabelText('Commission Rate % *'));
    await userEvent.type(screen.getByLabelText('Commission Rate % *'), '150');
    fireEvent.submit(screen.getByRole('button', { name: 'Create Agent' }).closest('form')!);
    expect(await screen.findByText(/less than or equal to 100/i)).toBeInTheDocument();

    await userEvent.type(screen.getByLabelText('Login Name *'), 'dup');
    await userEvent.clear(screen.getByLabelText('Commission Rate % *'));
    await userEvent.type(screen.getByLabelText('Commission Rate % *'), '40');
    await userEvent.click(screen.getByRole('button', { name: 'Create Agent' }));
    expect(await screen.findByRole('alert')).toHaveTextContent("Login name 'dup' is already taken.");

    await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(screen.queryByRole('heading', { name: 'Create Agent' })).not.toBeInTheDocument();
  });

  it('edits an agent', async () => {
    mocked.listAgents.mockResolvedValue([AGENT]);
    mocked.updateAgent.mockResolvedValue(AGENT);
    render();

    await userEvent.click(await screen.findByRole('button', { name: 'Edit' }));
    expect(screen.getByLabelText('Display Name')).toHaveValue('Third');
    await userEvent.clear(screen.getByLabelText('Credit Limit Max'));
    await userEvent.type(screen.getByLabelText('Credit Limit Max'), '12000');
    await userEvent.click(screen.getByRole('button', { name: 'Save Changes' }));

    await waitFor(() => expect(screen.queryByRole('heading', { name: 'Edit Agent' })).not.toBeInTheDocument());
    expect(mocked.updateAgent).toHaveBeenCalledWith(3, expect.objectContaining({ creditLimitMax: 12000, updatedBy: 'master01' }));
  });

  it('shows why an edit was refused', async () => {
    mocked.listAgents.mockResolvedValue([OTHER]);
    mocked.updateAgent.mockRejectedValue(httpError(403));
    render();

    await userEvent.click(await screen.findByRole('button', { name: 'Edit' }));
    expect(screen.getByLabelText('Display Name')).toHaveValue('');
    await userEvent.click(screen.getByRole('button', { name: 'Save Changes' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('You are not allowed to make this change.');
    await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(screen.queryByRole('heading', { name: 'Edit Agent' })).not.toBeInTheDocument();
  });

  it('moves an agent under an active agent other than itself', async () => {
    mocked.listAgents.mockResolvedValue([AGENT, OTHER, RETIRED]);
    mocked.moveAgent.mockResolvedValue(AGENT);
    render();

    const row = (await screen.findByText('agent03')).closest('tr')!;
    await userEvent.click(within(row).getByRole('button', { name: 'Move' }));
    const parent = screen.getByLabelText('New Parent Agent *');
    expect(within(parent).getAllByRole('option').map((o) => o.textContent)).toEqual(['— Select —', 'agent04']);

    await userEvent.click(screen.getByRole('button', { name: 'Move Agent' }));
    expect(await screen.findByText('Select a parent agent')).toBeInTheDocument();

    await userEvent.selectOptions(parent, 'agent04');
    await userEvent.click(screen.getByRole('button', { name: 'Move Agent' }));
    await waitFor(() => expect(mocked.moveAgent).toHaveBeenCalledWith(3, { newParentAgentId: 4, updatedBy: 'master01' }));
    await waitFor(() => expect(screen.queryByLabelText('New Parent Agent *')).not.toBeInTheDocument());
  });

  it('shows why a move was refused, and cancels', async () => {
    mocked.listAgents.mockResolvedValue([AGENT, makeAgent({ id: 8, loginName: 'agent08', name: 'Eight' })]);
    mocked.moveAgent.mockRejectedValue(httpError(400, { title: 'An agent cannot move under its own sub-agent.' }));
    render();

    const row = (await screen.findAllByText('agent03'))[0].closest('tr')!;
    await userEvent.click(within(row).getByRole('button', { name: 'Move' }));
    await userEvent.selectOptions(screen.getByLabelText('New Parent Agent *'), 'agent08 — Eight');
    await userEvent.click(screen.getByRole('button', { name: 'Move Agent' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('An agent cannot move under its own sub-agent.');
    await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(screen.queryByLabelText('New Parent Agent *')).not.toBeInTheDocument();
  });

  it('deactivates only after confirmation, and shows a refusal', async () => {
    mocked.listAgents.mockResolvedValue([AGENT]);
    mocked.deactivateAgent.mockRejectedValue(httpError(409, { title: 'The agent still has active customers.' }));
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValueOnce(true);
    render();

    await userEvent.click(await screen.findByRole('button', { name: 'Deactivate' }));
    expect(confirm).toHaveBeenCalledWith('Deactivate agent03?');
    expect(mocked.deactivateAgent).not.toHaveBeenCalled();

    await userEvent.click(screen.getByRole('button', { name: 'Deactivate' }));
    await waitFor(() => expect(mocked.deactivateAgent).toHaveBeenCalledWith(3, 'master01'));
    expect(await screen.findByRole('alert')).toHaveTextContent('The agent still has active customers.');
  });

  it('offers no changes to a login that can only read agents', async () => {
    asAgentReader();
    mocked.listAgents.mockResolvedValue([AGENT]);
    render();

    expect(await screen.findByText('agent03')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: '+ New Agent' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Edit' })).not.toBeInTheDocument();
  });
});

describe('AgentDetailPage', () => {
  const render = (at = '/agents/3') => renderAt(<AgentDetailPage />, { path: '/agents/:id', at });

  beforeEach(() => {
    mocked.getAgent.mockResolvedValue(AGENT);
    mocked.getSubAgents.mockResolvedValue([]);
    mocked.getCustomersByAgent.mockResolvedValue(paged([]));
    mocked.getAgentMakeup.mockResolvedValue({ agentId: 3, agentLoginName: 'agent03', currentMakeup: 0 });
    mocked.getDistributionHistory.mockResolvedValue([]);
    mocked.getAgentPosition.mockReturnValue(new Promise(() => {}));
    mocked.getAgentFigures.mockReturnValue(new Promise(() => {}));
  });

  it('shows the agent and opens each tab', async () => {
    render();

    expect(await screen.findByRole('heading', { name: 'agent03' })).toBeInTheDocument();
    expect(screen.getByText('Parent:')).toBeInTheDocument();
    expect(screen.getByText('WeeklyProfit 50%')).toBeInTheDocument();
    expect(screen.getByText('Agent Info')).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Sub-Agents' }));
    expect(await screen.findByText('No sub-agents under this agent.')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Customers' }));
    expect(await screen.findByText('No customers assigned to this agent.')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Settlement' }));
    expect(await screen.findByText('No distribution history found.')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Position & Figures' }));
    expect(screen.getByText('Loading figures…')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Overview' }));
    expect(screen.getByText('Agent Info')).toBeInTheDocument();
  });

  it('opens the tab a link asks for', async () => {
    render('/agents/3?tab=figures');
    expect(await screen.findByText('Loading figures…')).toBeInTheDocument();
  });

  it('ignores a tab it does not have', async () => {
    render('/agents/3?tab=nope');
    expect(await screen.findByText('Agent Info')).toBeInTheDocument();
  });

  it('shows an inactive top-level agent without a parent', async () => {
    mocked.getAgent.mockResolvedValue(makeAgent({ isActive: false, parentLoginName: undefined, name: undefined, agentType: 'Master' }));
    render();

    expect(await screen.findAllByText('Inactive')).not.toHaveLength(0);
    expect(screen.queryByText('Parent:')).not.toBeInTheDocument();
  });

  it('says not found on a 404 and could not load otherwise', async () => {
    mocked.getAgent.mockRejectedValueOnce(httpError(404));
    const { unmount } = render();
    expect(await screen.findByText('Agent not found.')).toBeInTheDocument();
    unmount();

    mocked.getAgent.mockRejectedValueOnce(httpError(500));
    render();
    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the agent.');
  });

  it('does not ask for an agent whose id is not a number', async () => {
    render('/agents/abc');
    expect(await screen.findByText('Agent not found.')).toBeInTheDocument();
    expect(mocked.getAgent).not.toHaveBeenCalled();
  });
});

describe('OverviewTab (through the agent page)', () => {
  beforeEach(() => mocked.getAgent.mockResolvedValue(AGENT));
  const render = () => renderAt(<AgentDetailPage />, { path: '/agents/:id', at: '/agents/3' });

  it('edits the agent info', async () => {
    mocked.updateAgent.mockResolvedValue(AGENT);
    render();

    await userEvent.click(await screen.findByRole('button', { name: 'Edit agent info' }));
    await userEvent.selectOptions(screen.getByLabelText('Commission Type'), 'RedFigure');
    await userEvent.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(mocked.updateAgent).toHaveBeenCalledWith(3, expect.objectContaining({ commissionType: 'RedFigure', updatedBy: 'master01' })));
    await waitFor(() => expect(screen.queryByLabelText('Commission Type')).not.toBeInTheDocument());
  });

  it('validates and shows a refused info edit, then cancels', async () => {
    mocked.updateAgent.mockRejectedValue(httpError(500));
    render();

    await userEvent.click(await screen.findByRole('button', { name: 'Edit agent info' }));
    await userEvent.clear(screen.getByLabelText('Commission Rate (%)'));
    await userEvent.type(screen.getByLabelText('Commission Rate (%)'), '101');
    await userEvent.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByText(/less than or equal to 100/i)).toBeInTheDocument();

    await userEvent.clear(screen.getByLabelText('Commission Rate (%)'));
    await userEvent.type(screen.getByLabelText('Commission Rate (%)'), '10');
    await userEvent.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('The change was not saved.');
    await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(screen.getByRole('button', { name: 'Edit agent info' })).toBeInTheDocument();
  });

  it('edits the limits', async () => {
    mocked.updateAgentCreditLimits.mockResolvedValue(AGENT);
    render();

    await userEvent.click(await screen.findByRole('button', { name: 'Edit limits' }));
    await userEvent.clear(screen.getByLabelText('Wager Limit Max'));
    await userEvent.type(screen.getByLabelText('Wager Limit Max'), '3000');
    await userEvent.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(mocked.updateAgentCreditLimits).toHaveBeenCalledWith(3, { creditLimitMax: 10000, wagerLimitMax: 3000, updatedBy: 'master01' }));
  });

  it('validates and shows refused limits, then cancels', async () => {
    mocked.updateAgentCreditLimits.mockRejectedValue(httpError(400, { title: 'Exceeds the parent agent maximum.' }));
    render();

    await userEvent.click(await screen.findByRole('button', { name: 'Edit limits' }));
    await userEvent.clear(screen.getByLabelText('Credit Limit Max'));
    await userEvent.type(screen.getByLabelText('Credit Limit Max'), '-1');
    await userEvent.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByText(/greater than or equal to 0/i)).toBeInTheDocument();

    await userEvent.clear(screen.getByLabelText('Credit Limit Max'));
    await userEvent.type(screen.getByLabelText('Credit Limit Max'), '99999');
    await userEvent.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Exceeds the parent agent maximum.');
    await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(screen.getByRole('button', { name: 'Edit limits' })).toBeInTheDocument();
  });

  it('deactivates after a confirmation and goes back to the agents', async () => {
    mocked.deactivateAgent.mockResolvedValue(undefined as never);
    render();

    await userEvent.click(await screen.findByRole('button', { name: 'Deactivate Agent' }));
    await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    await userEvent.click(screen.getByRole('button', { name: 'Deactivate Agent' }));
    await userEvent.click(screen.getByRole('button', { name: 'Confirm' }));

    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent('/agents'));
    expect(mocked.deactivateAgent).toHaveBeenCalledWith(3, 'master01');
  });

  it('shows why a deactivation was refused', async () => {
    mocked.deactivateAgent.mockRejectedValue(httpError(403));
    render();

    await userEvent.click(await screen.findByRole('button', { name: 'Deactivate Agent' }));
    await userEvent.click(screen.getByRole('button', { name: 'Confirm' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('You are not allowed to make this change.');
  });

  it('is read-only for a login that cannot manage agents', async () => {
    asAgentReader();
    render();

    expect(await screen.findByText('Agent Info')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Edit agent info' })).not.toBeInTheDocument();
    expect(screen.queryByText('Danger Zone')).not.toBeInTheDocument();
  });
});

describe('SubAgentsTab (through the agent page)', () => {
  const render = () => renderAt(<AgentDetailPage />, { path: '/agents/:id', at: '/agents/3?tab=sub-agents' });
  beforeEach(() => mocked.getAgent.mockResolvedValue(AGENT));

  it('lists sub-agents and opens one', async () => {
    mocked.getSubAgents.mockResolvedValue([OTHER, makeAgent({ id: 6, loginName: 'agent06', isActive: false })]);
    render();

    expect(await screen.findByText('(2)')).toBeInTheDocument();
    expect(screen.getAllByText('Inactive')).toHaveLength(1);
    await userEvent.click(screen.getByText('agent04'));
    expect(screen.getByTestId('location')).toHaveTextContent('/agents/4');
  });

  it('reports a failed load', async () => {
    mocked.getSubAgents.mockRejectedValue(httpError(500));
    render();
    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the sub-agents.');
  });

  it('creates a sub-agent and keeps its password on screen until Done', async () => {
    mocked.getSubAgents.mockResolvedValue([]);
    mocked.createAgent.mockResolvedValue({ ...OTHER, loginName: 'sub10', temporaryPassword: 'Once-42' } as never);
    render();

    await userEvent.click(await screen.findByRole('button', { name: '+ Add Sub-Agent' }));
    await userEvent.type(screen.getByLabelText('Login Name *'), 'sub10');
    await userEvent.click(screen.getByRole('button', { name: 'Create' }));

    expect(await screen.findByRole('heading', { name: 'Sub-Agent Created' })).toBeInTheDocument();
    expect(screen.getByText('Once-42')).toBeInTheDocument();
    expect(mocked.createAgent).toHaveBeenCalledWith(expect.objectContaining({ loginName: 'sub10', parentAgentId: 3, agentType: 'SubAgent', createdBy: 'master01' }));
    await userEvent.click(screen.getByRole('button', { name: 'Done' }));
    expect(screen.queryByText('Once-42')).not.toBeInTheDocument();
  });

  it('says when the service sent no password', async () => {
    mocked.getSubAgents.mockResolvedValue([]);
    mocked.createAgent.mockResolvedValue({ ...OTHER, loginName: 'sub11' } as never);
    render();

    await userEvent.click(await screen.findByRole('button', { name: '+ Add Sub-Agent' }));
    await userEvent.type(screen.getByLabelText('Login Name *'), 'sub11');
    await userEvent.click(screen.getByRole('button', { name: 'Create' }));
    expect(await screen.findByText('— not available —')).toBeInTheDocument();
  });

  it('validates, shows a refusal, and cancels', async () => {
    mocked.getSubAgents.mockResolvedValue([]);
    mocked.createAgent.mockRejectedValue(httpError(400, { error: 'Sub-agent credit exceeds the parent maximum.' }));
    render();

    await userEvent.click(await screen.findByRole('button', { name: '+ Add Sub-Agent' }));
    await userEvent.click(screen.getByRole('button', { name: 'Create' }));
    expect(mocked.createAgent).not.toHaveBeenCalled();

    await userEvent.type(screen.getByLabelText('Login Name *'), 'sub12');
    await userEvent.click(screen.getByRole('button', { name: 'Create' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Sub-agent credit exceeds the parent maximum.');
    await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(screen.queryByRole('heading', { name: 'Create Sub-Agent' })).not.toBeInTheDocument();
  });
});

describe('CustomersTab (through the agent page)', () => {
  const render = () => renderAt(<AgentDetailPage />, { path: '/agents/:id', at: '/agents/3?tab=customers' });
  beforeEach(() => mocked.getAgent.mockResolvedValue(AGENT));

  it('pages through the agent\'s customers and opens one', async () => {
    mocked.getCustomersByAgent.mockImplementation(async (_agent, page = 1) => paged(
      page === 1
        ? [makeCustomer({ id: 11, loginName: 'c11' }), makeCustomer({ id: 12, loginName: 'c12', status: 'Suspended', alternateLoginName: 'alt12' }), makeCustomer({ id: 13, loginName: 'c13', status: 'Closed' as never })]
        : [makeCustomer({ id: 14, loginName: 'c14' })],
      { page, totalPages: 2, totalCount: 4, hasPrevious: page > 1, hasNext: page < 2 },
    ));
    render();

    expect(await screen.findByText('Page 1 of 2 · 4 total')).toBeInTheDocument();
    expect(screen.getByText('Suspended')).toHaveClass('bg-yellow-100');
    expect(screen.getByText('Closed')).toHaveClass('bg-red-100');
    expect(screen.getByText('alt12')).toBeInTheDocument();
    expect(mocked.getCustomersByAgent).toHaveBeenCalledWith(3, 1, 25);

    await userEvent.click(screen.getByRole('button', { name: /Next/ }));
    expect(await screen.findByText('c14')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: /Prev/ }));
    await userEvent.click(await screen.findByText('c11'));
    expect(screen.getByTestId('location')).toHaveTextContent('/customers/11');
  });

  it('reports a failed load', async () => {
    mocked.getCustomersByAgent.mockRejectedValue(httpError(500));
    render();
    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the customers.');
  });
});

describe('SettlementTab (through the agent page)', () => {
  const render = () => renderAt(<AgentDetailPage />, { path: '/agents/:id', at: '/agents/3?tab=settlement' });
  beforeEach(() => {
    mocked.getAgent.mockResolvedValue(AGENT);
    mocked.getAgentMakeup.mockResolvedValue({ agentId: 3, agentLoginName: 'agent03', currentMakeup: -150, asOfWeekEnding: '2026-11-29' });
  });

  it('shows the makeup, the history, and expands a week', async () => {
    mocked.getDistributionHistory.mockResolvedValue([
      distribution(),
      distribution({ id: 2, weekEnding: '2026-11-29', netAmount: -50, isConfirmed: true, confirmedAt: '2026-11-30T12:00:00Z' }),
    ]);
    render();

    expect(await screen.findByText('-$150.00')).toHaveClass('text-red-600');
    expect(screen.getByText('As of week ending Nov 29, 2026')).toBeInTheDocument();
    expect(await screen.findByText('Dec 6, 2026')).toBeInTheDocument();
    expect(screen.getByText('-$50.00')).toHaveClass('text-red-700');

    await userEvent.click(screen.getByText('Nov 29, 2026'));
    expect(screen.getByText('Confirmed at Nov 30, 2026')).toBeInTheDocument();
    await userEvent.click(screen.getByText('Nov 29, 2026'));
    expect(screen.queryByText('Confirmed at Nov 30, 2026')).not.toBeInTheDocument();

    await userEvent.selectOptions(screen.getByLabelText('History range'), '26');
    await waitFor(() => expect(mocked.getDistributionHistory).toHaveBeenLastCalledWith(3, 26));
  });

  it('calculates the chosen week', async () => {
    mocked.getDistributionHistory.mockResolvedValue([]);
    mocked.calculateDistribution.mockResolvedValue(distribution());
    render();

    fireEvent.change(await screen.findByLabelText('Week Ending (Sunday)'), { target: { value: '2026-11-29' } });
    await userEvent.click(screen.getByRole('button', { name: 'Calculate' }));
    await waitFor(() => expect(mocked.calculateDistribution).toHaveBeenCalledWith(3, '2026-11-29', 'master01'));
  });

  it('shows why a calculation was refused', async () => {
    mocked.getDistributionHistory.mockResolvedValue([]);
    mocked.calculateDistribution.mockRejectedValue(httpError(409, { title: 'The week is already confirmed.' }));
    render();

    await userEvent.click(await screen.findByRole('button', { name: 'Calculate' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('The week is already confirmed.');
  });

  it('confirms a pending week without expanding it, and shows a refusal', async () => {
    mocked.getDistributionHistory.mockResolvedValue([distribution()]);
    mocked.confirmDistribution.mockRejectedValueOnce(httpError(500)).mockResolvedValueOnce(distribution({ isConfirmed: true }));
    render();

    await userEvent.click(await screen.findByRole('button', { name: 'Confirm' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('The distribution was not confirmed.');
    expect(screen.queryByText('Sports Win')).not.toBeInTheDocument();
    expect(mocked.confirmDistribution).toHaveBeenCalledWith(3, '2026-12-06', 'master01');

    await userEvent.click(screen.getByRole('button', { name: 'Confirm' }));
    await waitFor(() => expect(mocked.confirmDistribution).toHaveBeenCalledTimes(2));
  });

  it('reports a failed history load', async () => {
    mocked.getDistributionHistory.mockRejectedValue(httpError(500));
    render();
    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the distribution history.');
  });

  it('shows no makeup date when there is none, and no actions to a reader', async () => {
    asAgentReader();
    mocked.getAgentMakeup.mockResolvedValue({ agentId: 3, agentLoginName: 'agent03', currentMakeup: 25 });
    mocked.getDistributionHistory.mockResolvedValue([distribution()]);
    render();

    expect(await screen.findByText('$25.00')).toHaveClass('text-gray-800');
    expect(screen.queryByText(/As of week ending/)).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Calculate' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Confirm' })).not.toBeInTheDocument();
  });
});

describe('FiguresTab (through the agent page)', () => {
  const render = () => renderAt(<AgentDetailPage />, { path: '/agents/:id', at: '/agents/3?tab=figures' });
  const POSITION: AgentPosition = {
    agentId: 3, agentLoginName: 'agent03', totalCustomers: 4, activeCustomers: 3, totalCurrentBalance: -400,
    totalPendingWager: 75, totalPendingWagerCount: 1, totalFreePlay: 20, totalCreditLimit: 4000, totalAvailableCredit: 3600,
    asOf: '2026-12-07T09:00:00Z',
  };
  const FIGURES: AgentFigures = {
    agentId: 3, agentLoginName: 'agent03', from: '2026-12-07', to: '2026-12-07', totalCredits: 500, totalDebits: 700,
    netTransactions: -200, casinoAdjustments: 10, freePlayIssued: 5, transactionCount: 6,
    customers: [
      { customerId: 1, loginName: 'player01', credits: 500, debits: 100, net: 400, casinoAdj: 10, currentBalance: 50, txCount: 4 },
      { customerId: 2, loginName: 'player02', credits: 0, debits: 600, net: -600, casinoAdj: 0, currentBalance: -600, txCount: 2 },
    ],
  } as AgentFigures;

  beforeEach(() => mocked.getAgent.mockResolvedValue(AGENT));

  it('shows the position and the figures per customer', async () => {
    mocked.getAgentPosition.mockResolvedValue(POSITION);
    mocked.getAgentFigures.mockResolvedValue(FIGURES);
    render();

    expect(await screen.findByText('-$400.00')).toHaveClass('text-red-600');
    expect(screen.getByText(/3 active \/ 4 total customers/)).toHaveTextContent('1 pending wager ·');
    expect(await screen.findByText('player02')).toBeInTheDocument();
    // player02's net and balance are both -$600.00, in red.
    screen.getAllByText('-$600.00').forEach((cell) => expect(cell).toHaveClass('text-red-600'));
    expect(screen.getAllByText('-$200.00')[0]).toBeInTheDocument();
  });

  it('asks again for the dates chosen, and on Refresh', async () => {
    mocked.getAgentPosition.mockResolvedValue({ ...POSITION, totalPendingWagerCount: 2 });
    mocked.getAgentFigures.mockResolvedValue({ ...FIGURES, customers: [] });
    render();

    expect(await screen.findByText('No transactions in this period.')).toBeInTheDocument();
    expect(screen.getByText(/2 pending wagers/)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('From'), { target: { value: '2026-11-01' } });
    fireEvent.change(screen.getByLabelText('To'), { target: { value: '2026-11-30' } });
    await waitFor(() => expect(mocked.getAgentFigures).toHaveBeenLastCalledWith(3, '2026-11-01', '2026-11-30'));

    const calls = mocked.getAgentFigures.mock.calls.length;
    await userEvent.click(screen.getByRole('button', { name: 'Refresh' }));
    await waitFor(() => expect(mocked.getAgentFigures.mock.calls.length).toBe(calls + 1));
  });

  it('reports failed loads of the position and of the figures', async () => {
    mocked.getAgentPosition.mockRejectedValue(httpError(500));
    mocked.getAgentFigures.mockRejectedValue(httpError(500));
    render();

    expect(await screen.findByText('Could not load the position.')).toBeInTheDocument();
    expect(await screen.findByText('Could not load the figures.')).toBeInTheDocument();
  });
});

describe('SettlementPage', () => {
  const render = () => renderAt(<SettlementPage />, { path: '/settlement', at: '/settlement' });
  const rowOf = (login: string) => screen.getByRole('link', { name: login }).closest('tr')!;

  beforeEach(() => {
    mocked.getAgentMakeup.mockImplementation(async (id) => ({ agentId: id, agentLoginName: '', currentMakeup: id === 3 ? -20 : 0 }));
  });

  it('lists the active agents with their makeup', async () => {
    mocked.listAgents.mockResolvedValue([AGENT, OTHER, RETIRED]);
    render();

    expect(screen.getByText('Loading agents…')).toBeInTheDocument();
    expect(await screen.findByText('2 active agents')).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'agent05' })).not.toBeInTheDocument();
    expect(await within(rowOf('agent03')).findByText('-$20.00')).toHaveClass('text-red-600');
    expect(within(rowOf('agent03')).getByText('Pending')).toBeInTheDocument();
  });

  it('calculates and then confirms one agent', async () => {
    mocked.listAgents.mockResolvedValue([AGENT]);
    mocked.calculateDistribution.mockResolvedValue(distribution({ netAmount: -75, commissionAmount: 0 }));
    mocked.confirmDistribution.mockResolvedValue(distribution({ netAmount: -75, isConfirmed: true }));
    render();

    await userEvent.click(await within(await screen.findByRole('row', { name: /agent03/ })).findByRole('button', { name: 'Calculate' }));
    expect(await within(rowOf('agent03')).findByText('Calculated')).toBeInTheDocument();
    expect(within(rowOf('agent03')).getByText('-$75.00')).toHaveClass('text-red-600');

    await userEvent.click(within(rowOf('agent03')).getByRole('button', { name: 'Confirm' }));
    expect(await within(rowOf('agent03')).findByText('Confirmed')).toBeInTheDocument();
    expect(within(rowOf('agent03')).queryByRole('button', { name: 'Calculate' })).not.toBeInTheDocument();
  });

  it('shows on the row why a calculation or a confirmation failed', async () => {
    mocked.listAgents.mockResolvedValue([AGENT]);
    mocked.calculateDistribution
      .mockRejectedValueOnce(httpError(500))
      .mockResolvedValueOnce(distribution());
    mocked.confirmDistribution.mockRejectedValue(httpError(409, { title: 'Already confirmed.' }));
    render();

    await userEvent.click(await within(await screen.findByRole('row', { name: /agent03/ })).findByRole('button', { name: 'Calculate' }));
    expect(await within(rowOf('agent03')).findByRole('alert')).toHaveTextContent('Not calculated.');

    await userEvent.click(within(rowOf('agent03')).getByRole('button', { name: 'Calculate' }));
    await userEvent.click(await within(rowOf('agent03')).findByRole('button', { name: 'Confirm' }));
    expect(await within(rowOf('agent03')).findByRole('alert')).toHaveTextContent('Already confirmed.');
  });

  it('calculates all, keeps going past a failure, and counts it', async () => {
    mocked.listAgents.mockResolvedValue([AGENT, OTHER]);
    mocked.calculateDistribution.mockImplementation(async (id) => {
      if (id === 4) throw httpError(500);
      return distribution({ agentId: id });
    });
    render();

    await userEvent.click(await screen.findByRole('button', { name: 'Calculate All' }));

    expect(await screen.findByRole('status')).toHaveTextContent('1 of 2 agents could not be calculated.');
    expect(within(rowOf('agent03')).getByText('Calculated')).toBeInTheDocument();
    expect(within(rowOf('agent04')).getByText('Pending')).toBeInTheDocument();
  });

  it('says when every agent was calculated, and starts over for a new week', async () => {
    mocked.listAgents.mockResolvedValue([AGENT]);
    mocked.calculateDistribution.mockResolvedValue(distribution());
    render();

    await userEvent.click(await screen.findByRole('button', { name: 'Calculate All' }));
    expect(await screen.findByRole('status')).toHaveTextContent('All 1 agents calculated.');
    expect(within(rowOf('agent03')).getByText('Calculated')).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText('Week Ending (Sunday)'), { target: { value: '2026-11-29' } });
    expect(screen.queryByRole('status')).not.toBeInTheDocument();
    expect(within(rowOf('agent03')).getByText('Pending')).toBeInTheDocument();
    expect(screen.getByText('Nov 29, 2026')).toBeInTheDocument();
  });

  it('holds the week while Calculate All runs', async () => {
    mocked.listAgents.mockResolvedValue([AGENT]);
    let finish: (d: AgentDistribution) => void = () => {};
    mocked.calculateDistribution.mockReturnValue(new Promise((resolve) => { finish = resolve; }));
    render();

    await userEvent.click(await screen.findByRole('button', { name: 'Calculate All' }));
    expect(screen.getByLabelText('Week Ending (Sunday)')).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Calculating all…' })).toBeDisabled();
    finish(distribution());
    await waitFor(() => expect(screen.getByLabelText('Week Ending (Sunday)')).toBeEnabled());
  });

  it('says when there are no active agents, and when they could not be loaded', async () => {
    mocked.listAgents.mockResolvedValueOnce([RETIRED]);
    const { unmount } = render();
    expect(await screen.findByText('No active agents found.')).toBeInTheDocument();
    unmount();

    mocked.listAgents.mockRejectedValueOnce(httpError(500));
    render();
    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the agents.');
    expect(screen.queryByText('No active agents found.')).not.toBeInTheDocument();
  });

  it('offers no actions to a login that cannot manage agents', async () => {
    asAgentReader();
    mocked.listAgents.mockResolvedValue([AGENT]);
    render();

    expect(await screen.findByRole('link', { name: 'agent03' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Calculate All' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Calculate' })).not.toBeInTheDocument();
  });
});

describe('PositionPage', () => {
  const render = () => renderAt(<PositionPage />, { path: '/position', at: '/position' });
  const summary = (overrides: Partial<AgentPositionSummary>): AgentPositionSummary => ({
    agentId: 3, loginName: 'agent03', agentType: 'Agent', customerCount: 2, totalBalance: 100, totalPending: 0,
    totalCreditLimit: 1000, totalAvailableCredit: 800, ...overrides,
  });

  it('totals the agents and colours utilisation', async () => {
    mocked.getAgentPositionSummary.mockResolvedValue([
      summary({}),
      summary({ agentId: 4, loginName: 'agent04', name: 'Four', agentType: 'Master', totalCreditLimit: 1000, totalAvailableCredit: 250, totalBalance: -900 }),
      summary({ agentId: 5, loginName: 'agent05', agentType: 'Odd', totalCreditLimit: 1000, totalAvailableCredit: 50 }),
      summary({ agentId: 6, loginName: 'agent06', agentType: 'SubAgent', totalCreditLimit: 0, totalAvailableCredit: -10 }),
    ]);
    render();

    expect(await screen.findByText('4 active agents')).toBeInTheDocument();
    expect(screen.getByText('20.0%')).toHaveClass('text-green-700');
    expect(screen.getByText('75.0%')).toHaveClass('text-yellow-600');
    expect(screen.getByText('95.0%')).toHaveClass('text-red-600');
    expect(screen.getByText('0.0%')).toHaveClass('text-green-700');
    expect(screen.getByRole('link', { name: 'agent04' })).toHaveAttribute('href', '/agents/4?tab=figures');
    // Totals: balance 100 - 900 + 100 + 100 = -600; available 800 + 250 + 50 - 10 = 1090.
    expect(screen.getAllByText('-$600.00')).toHaveLength(2);
    expect(screen.getAllByText('$1,090.00')).toHaveLength(2);
  });

  it('refreshes on request', async () => {
    mocked.getAgentPositionSummary.mockResolvedValue([summary({})]);
    render();

    await screen.findByText('1 active agents');
    await userEvent.click(screen.getByRole('button', { name: 'Refresh' }));
    await waitFor(() => expect(mocked.getAgentPositionSummary).toHaveBeenCalledTimes(2));
  });

  it('says when there are no agents, and when the report could not be loaded', async () => {
    mocked.getAgentPositionSummary.mockResolvedValueOnce([]);
    const { unmount } = render();
    expect(await screen.findByText('No active agents found.')).toBeInTheDocument();
    unmount();

    mocked.getAgentPositionSummary.mockRejectedValueOnce(httpError(500));
    render();
    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the position report.');
  });
});

describe('BatchTransactionsPage', () => {
  const render = () => renderAt(<BatchTransactionsPage />, { path: '/batch', at: '/batch' });

  async function fillRow(row: number, customerId: string, amount: string): Promise<void> {
    await userEvent.type(screen.getByLabelText(`Row ${row} customer ID`), customerId);
    await userEvent.type(screen.getByLabelText(`Row ${row} amount`), amount);
  }

  it('posts every row and shows the result of each', async () => {
    mocked.createBatchTransactions.mockResolvedValue({
      totalRequested: 2, succeeded: 1, failed: 1,
      results: [{ index: 0, isSuccess: true }, { index: 1, isSuccess: false, error: 'Customer not found.', errorCode: 'NOT_FOUND' }],
    });
    render();

    await fillRow(1, '11', '50');
    await userEvent.click(screen.getByRole('button', { name: '+ Add Row' }));
    await fillRow(2, '99', '20');
    await userEvent.selectOptions(screen.getByLabelText('Row 2 code'), 'Debit');
    await userEvent.selectOptions(screen.getByLabelText('Row 2 type'), 'Wire');
    await userEvent.type(screen.getByLabelText('Row 2 reference'), 'W-9');
    expect(screen.getByText('$50.00')).toBeInTheDocument();
    expect(screen.getByText('$20.00')).toBeInTheDocument();

    await userEvent.click(screen.getByLabelText('Stop on first error'));
    await userEvent.click(screen.getByRole('button', { name: 'Submit 2 Transactions' }));

    expect(await screen.findByRole('status')).toHaveTextContent('Batch complete — 1 succeeded, 1 failed');
    expect(screen.getByText('Row 2: Customer not found. (NOT_FOUND)')).toBeInTheDocument();
    expect(mocked.createBatchTransactions.mock.calls[0][0]).toEqual({
      stopOnFirstError: true,
      transactions: [
        { customerId: 11, code: 'Credit', type: 'Wire', amount: 50, description: undefined, reference: undefined, paymentMethod: undefined, enteredBy: 'master01' },
        { customerId: 99, code: 'Debit', type: 'Wire', amount: 20, description: undefined, reference: 'W-9', paymentMethod: undefined, enteredBy: 'master01' },
      ],
    });
  });

  it('says a failed row was not posted when the service gave no reason', async () => {
    mocked.createBatchTransactions.mockResolvedValue({ totalRequested: 1, succeeded: 0, failed: 1, results: [{ index: 0, isSuccess: false }] });
    render();

    await fillRow(1, '11', '5');
    await userEvent.click(screen.getByRole('button', { name: 'Submit 1 Transaction' }));
    expect(await screen.findByText('Row 1: Not posted.')).toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveClass('bg-red-900/40');
  });

  it('clears the results when a row is removed, since they no longer line up', async () => {
    mocked.createBatchTransactions.mockResolvedValue({ totalRequested: 2, succeeded: 2, failed: 0, results: [{ index: 0, isSuccess: true }, { index: 1, isSuccess: true }] });
    render();

    await fillRow(1, '11', '5');
    await userEvent.click(screen.getByRole('button', { name: '+ Add Row' }));
    await fillRow(2, '12', '6');
    await userEvent.click(screen.getByRole('button', { name: 'Submit 2 Transactions' }));
    expect(await screen.findByRole('status')).toHaveClass('bg-green-900/40');
    expect(screen.getAllByText('✓')).toHaveLength(2);

    await userEvent.click(screen.getByRole('button', { name: 'Remove row 1' }));
    expect(screen.queryByRole('status')).not.toBeInTheDocument();
    expect(screen.queryByText('✓')).not.toBeInTheDocument();
    expect(screen.getByLabelText('Row 1 customer ID')).toHaveValue(12);
  });

  it('validates the rows before posting', async () => {
    render();
    // A browser stops this submit at the amount's min="0.01" first; the schema is the backstop.
    fireEvent.submit(screen.getByRole('button', { name: 'Submit 1 Transaction' }).closest('form')!);

    await waitFor(() => expect(screen.getByLabelText('Row 1 customer ID')).toHaveClass('border-red-500'));
    expect(screen.getByLabelText('Row 1 amount')).toHaveClass('border-red-500');
    expect(mocked.createBatchTransactions).not.toHaveBeenCalled();
  });

  it('shows why the whole batch was refused', async () => {
    mocked.createBatchTransactions.mockRejectedValue(httpError(400, { error: 'Batch cannot exceed 200 transactions.' }));
    render();

    await fillRow(1, '11', '5');
    await userEvent.click(screen.getByRole('button', { name: 'Submit 1 Transaction' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Batch cannot exceed 200 transactions.');
  });

  it('adds five rows at once and clears back to one', async () => {
    mocked.createBatchTransactions.mockResolvedValue({ totalRequested: 1, succeeded: 1, failed: 0, results: [{ index: 0, isSuccess: true }] });
    render();

    await fillRow(1, '11', '5');
    await userEvent.click(screen.getByRole('button', { name: 'Submit 1 Transaction' }));
    await screen.findByRole('status');
    await userEvent.click(screen.getByRole('button', { name: '+ Add 5 Rows' }));
    expect(screen.getByRole('button', { name: 'Submit 6 Transactions' })).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Clear' }));
    expect(screen.getByRole('button', { name: 'Submit 1 Transaction' })).toBeInTheDocument();
    expect(screen.getByLabelText('Row 1 customer ID')).toHaveValue(0);
    expect(screen.queryByRole('status')).not.toBeInTheDocument();
  });

  it('starts a deposit-only cashier on a credit of cash, and offers nothing else', () => {
    signIn({ roles: ['Cashier'], userType: 'Employee', agentId: null, permissions: ['Accounts.Deposit'] });
    render();

    expect(within(screen.getByLabelText('Row 1 code')).getAllByRole('option').map((o) => o.textContent)).toEqual(['Credit']);
    expect(within(screen.getByLabelText('Row 1 type')).getAllByRole('option').map((o) => o.textContent))
      .toEqual(['Wire', 'Cash', 'Check', 'BankTransfer']);
    expect(screen.getByLabelText('Row 1 type')).toHaveValue('Wire');
  });

  it('starts a withdraw-only cashier on a debit', () => {
    signIn({ roles: ['Cashier'], userType: 'Employee', agentId: null, permissions: ['Accounts.Withdraw'] });
    render();

    expect(screen.getByLabelText('Row 1 code')).toHaveValue('Debit');
  });
});
