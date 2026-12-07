import { describe, it, expect, vi, beforeEach } from 'vitest';
import { screen, waitFor, within, fireEvent } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import * as api from '../api/accountsApi';
import LimitsTab from '../pages/customer-tabs/LimitsTab';
import TransactionsTab from '../pages/customer-tabs/TransactionsTab';
import PermissionsTab from '../pages/customer-tabs/PermissionsTab';
import FreePlayTab from '../pages/customer-tabs/FreePlayTab';
import CommentsTab from '../pages/customer-tabs/CommentsTab';
import CustomerDashboardPage from '../pages/CustomerDashboardPage';
import CreateCustomerPage from '../pages/CreateCustomerPage';
import AgentHierarchyPage from '../pages/AgentHierarchyPage';
import CustomerListPage from '../pages/CustomerListPage';
import { useAuthStore } from '../stores/authStore';
import type { CustomerPermissions, Transaction } from '../types/accounts';
import { httpError, makeCustomer, paged, renderAt, signIn } from './helpers';

vi.mock('../api/accountsApi');
const mocked = vi.mocked(api);

const CUSTOMER = makeCustomer();
const asAgent = () => signIn({ roles: ['Agent'], loginName: 'agent03' });
const asCashier = () => signIn({ roles: ['Cashier'], userType: 'Employee', agentId: null, permissions: ['Accounts.Read', 'Accounts.Deposit'] });
const asReadOnly = () => signIn({ roles: ['ReadOnly'], userType: 'Employee', agentId: null, permissions: ['Accounts.Read'] });

beforeEach(() => {
  vi.resetAllMocks();
  useAuthStore.getState().clearAuth();
  asAgent();
});

describe('LimitsTab', () => {
  beforeEach(() => {
    mocked.getCustomerWagerLimits.mockResolvedValue({
      customerId: 1, maxStraightWager: 200, maxParlayWager: 100, maxParlayPayout: 2000, maxTeaserWager: 50,
      maxIfBetWager: 75, maxParlayLegs: 8, minimumWager: 5, updatedAt: '', updatedBy: '',
    } as never);
    mocked.getCustomerCasinoLimits.mockResolvedValue({ customerId: 1, casinoWagerLimit: 300, casinoCreditLimit: 400 } as never);
  });

  it('keeps the customer\'s hard credit limit when saving credit limits', async () => {
    mocked.updateCreditLimits.mockResolvedValue(CUSTOMER);
    renderAt(<LimitsTab customer={CUSTOMER} />);

    expect(screen.getByLabelText('Hard Credit Limit')).toHaveValue(1500);
    await userEvent.clear(screen.getByLabelText('Credit Limit'));
    await userEvent.type(screen.getByLabelText('Credit Limit'), '1200');
    await userEvent.click(screen.getByRole('button', { name: 'Save Credit Limits' }));

    await waitFor(() => expect(mocked.updateCreditLimits).toHaveBeenCalledWith(1, {
      creditLimit: 1200, wagerLimit: 500, hardCreditLimit: 1500, updatedBy: 'agent03',
    }));
    expect(await screen.findByText('Saved.')).toBeInTheDocument();
  });

  it('starts the hard credit limit at 0 when the service did not send one', async () => {
    renderAt(<LimitsTab customer={makeCustomer({ balance: { ...CUSTOMER.balance, hardCreditLimit: null } })} />);
    expect(screen.getByLabelText('Hard Credit Limit')).toHaveValue(0);
  });

  it('rejects negative limits before saving', async () => {
    renderAt(<LimitsTab customer={CUSTOMER} />);
    await userEvent.clear(screen.getByLabelText('Wager Limit'));
    await userEvent.type(screen.getByLabelText('Wager Limit'), '-1');
    await userEvent.click(screen.getByRole('button', { name: 'Save Credit Limits' }));

    expect(await screen.findByText(/greater than or equal to 0/i)).toBeInTheDocument();
    expect(mocked.updateCreditLimits).not.toHaveBeenCalled();
  });

  it('shows why the credit limits were refused', async () => {
    mocked.updateCreditLimits.mockRejectedValue(httpError(400, { title: 'Credit limit exceeds the agent maximum.' }));
    renderAt(<LimitsTab customer={CUSTOMER} />);
    await userEvent.clear(screen.getByLabelText('Credit Limit'));
    await userEvent.type(screen.getByLabelText('Credit Limit'), '99999');
    await userEvent.click(screen.getByRole('button', { name: 'Save Credit Limits' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Credit limit exceeds the agent maximum.');
  });

  it('loads, edits and saves wager limits', async () => {
    mocked.updateCustomerWagerLimits.mockImplementation(async (_id, req) => ({ ...req, customerId: 1 }) as never);
    renderAt(<LimitsTab customer={CUSTOMER} />);

    expect(screen.getByText('Loading wager limits…')).toBeInTheDocument();
    await waitFor(() => expect(screen.getByLabelText('Max Parlay Legs')).toHaveValue(8));
    expect(screen.getByRole('button', { name: 'Save Wager Limits' })).toBeDisabled();

    await userEvent.clear(screen.getByLabelText('Minimum Wager'));
    await userEvent.type(screen.getByLabelText('Minimum Wager'), '10');
    await userEvent.click(screen.getByRole('button', { name: 'Save Wager Limits' }));

    await waitFor(() => expect(mocked.updateCustomerWagerLimits).toHaveBeenCalledWith(1, expect.objectContaining({ minimumWager: 10, maxParlayLegs: 8, updatedBy: 'agent03' })));
    await waitFor(() => expect(screen.getByRole('button', { name: 'Save Wager Limits' })).toBeDisabled());
  });

  it('shows why wager limits were refused', async () => {
    mocked.updateCustomerWagerLimits.mockRejectedValue(httpError(403));
    renderAt(<LimitsTab customer={CUSTOMER} />);
    await waitFor(() => expect(screen.getByLabelText('Max Teaser')).toHaveValue(50));
    await userEvent.type(screen.getByLabelText('Max Teaser'), '0');
    await userEvent.click(screen.getByRole('button', { name: 'Save Wager Limits' }));

    expect(await screen.findByText('You are not allowed to make this change.')).toBeInTheDocument();
  });

  it('loads, edits and saves casino limits, and shows a refusal', async () => {
    mocked.updateCustomerCasinoLimits
      .mockRejectedValueOnce(httpError(500))
      .mockResolvedValueOnce({ customerId: 1, casinoWagerLimit: 350, casinoCreditLimit: 400 } as never);
    renderAt(<LimitsTab customer={CUSTOMER} />);
    expect(screen.getByText('Loading casino limits…')).toBeInTheDocument();
    await waitFor(() => expect(screen.getByLabelText('Casino Wager Limit')).toHaveValue(300));

    await userEvent.clear(screen.getByLabelText('Casino Wager Limit'));
    await userEvent.type(screen.getByLabelText('Casino Wager Limit'), '350');
    await userEvent.click(screen.getByRole('button', { name: 'Save Casino Limits' }));
    expect(await screen.findByText('The change was not saved.')).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Save Casino Limits' }));
    await waitFor(() => expect(mocked.updateCustomerCasinoLimits).toHaveBeenLastCalledWith(1, { casinoWagerLimit: 350, casinoCreditLimit: 400, updatedBy: 'agent03' }));
  });

  it('is read-only for staff who cannot manage customers', async () => {
    asCashier();
    renderAt(<LimitsTab customer={CUSTOMER} />);

    expect(screen.getByLabelText('Credit Limit')).toBeDisabled();
    await waitFor(() => expect(screen.getByLabelText('Max Straight')).toBeDisabled());
  });
});

describe('TransactionsTab', () => {
  const TXN: Transaction = {
    id: 5, customerId: 1, code: 'Credit', type: 'Cash', amount: 50, balanceBefore: 0, balanceAfter: 50,
    description: 'deposit', reference: null, transactionDate: '2026-12-01T10:00:00Z', enteredBy: 'agent03', isVerified: true,
  } as unknown as Transaction;

  it('lists transactions with their verification', () => {
    renderAt(<TransactionsTab customerId={1} transactions={paged([TXN, { ...TXN, id: 6, code: 'Debit', isVerified: false, description: undefined, reference: 'R1' } as Transaction])} />);

    const rows = screen.getAllByRole('row').slice(1);
    expect(within(rows[0]).getByText('Yes')).toBeInTheDocument();
    expect(within(rows[0]).getByText('deposit')).toBeInTheDocument();
    expect(within(rows[1]).getByText('No')).toBeInTheDocument();
    expect(within(rows[1]).getByText('R1')).toBeInTheDocument();
  });

  it('says when there are no transactions', () => {
    renderAt(<TransactionsTab customerId={1} transactions={undefined} />);
    expect(screen.getByText('No transactions found.')).toBeInTheDocument();
  });

  it('posts a transaction an agent may post', async () => {
    mocked.createTransaction.mockResolvedValue(TXN);
    renderAt(<TransactionsTab customerId={1} transactions={paged([])} />);

    await userEvent.selectOptions(screen.getByLabelText('Code'), 'Debit');
    await userEvent.selectOptions(screen.getByLabelText('Type'), 'Wire');
    await userEvent.clear(screen.getByLabelText('Amount'));
    await userEvent.type(screen.getByLabelText('Amount'), '25');
    await userEvent.type(screen.getByLabelText('Reference'), 'W-1');
    await userEvent.click(screen.getByRole('button', { name: 'Post Transaction' }));

    await waitFor(() => expect(mocked.createTransaction).toHaveBeenCalledWith(expect.objectContaining({
      customerId: 1, code: 'Debit', type: 'Wire', amount: 25, reference: 'W-1', enteredBy: 'agent03',
    })));
  });

  it('requires a positive amount', async () => {
    renderAt(<TransactionsTab customerId={1} transactions={paged([])} />);
    await userEvent.click(screen.getByRole('button', { name: 'Post Transaction' }));

    expect(await screen.findByText('Amount must be positive')).toBeInTheDocument();
    expect(mocked.createTransaction).not.toHaveBeenCalled();
  });

  it('shows why a transaction was refused', async () => {
    mocked.createTransaction.mockRejectedValue(httpError(400, { title: 'Insufficient available credit.' }));
    renderAt(<TransactionsTab customerId={1} transactions={paged([])} />);
    await userEvent.clear(screen.getByLabelText('Amount'));
    await userEvent.type(screen.getByLabelText('Amount'), '10');
    await userEvent.click(screen.getByRole('button', { name: 'Post Transaction' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Insufficient available credit.');
  });

  it('offers a deposit-only cashier credits of cash movements only', () => {
    asCashier();
    renderAt(<TransactionsTab customerId={1} transactions={paged([])} />);

    expect(within(screen.getByLabelText('Code')).getAllByRole('option').map((o) => o.textContent)).toEqual(['Credit']);
    expect(within(screen.getByLabelText('Type')).getAllByRole('option').map((o) => o.textContent))
      .toEqual(['Cash', 'Wire', 'Check', 'Bank Transfer']);
  });

  it('moves the type to one the user may post when the code changes', async () => {
    signIn({ roles: ['Cashier'], userType: 'Employee', agentId: null, permissions: ['Accounts.Withdraw', 'Accounts.Write'] });
    renderAt(<TransactionsTab customerId={1} transactions={paged([])} />);

    // Credit: adjustments only (no Deposit); Debit: cash movements too.
    expect(screen.getByLabelText('Type')).toHaveValue('FreePlay');
    await userEvent.selectOptions(screen.getByLabelText('Code'), 'Debit');
    expect(within(screen.getByLabelText('Type')).getAllByRole('option')[0]).toHaveTextContent('Cash');
  });

  it('hides the form from a read-only login', () => {
    asReadOnly();
    renderAt(<TransactionsTab customerId={1} transactions={paged([])} />);
    expect(screen.queryByRole('button', { name: 'Post Transaction' })).not.toBeInTheDocument();
  });
});

describe('PermissionsTab', () => {
  const PERMS = {
    customerId: 1, webSportsEnabled: true, callInEnabled: false, internetEnabled: true, racebookEnabled: false,
    casinoEnabled: true, lotteryEnabled: false, liveDealerEnabled: false, horseEnabled: false, parlayEnabled: true,
    teaserEnabled: false, ifBetEnabled: true, reverseEnabled: true, accountLocked: false, receiveAlerts: true,
    updatedAt: '2026-12-01T10:00:00Z', updatedBy: 'admin',
  } as CustomerPermissions;

  it('shows the flags, saves a change and says who last changed them', async () => {
    mocked.getCustomerPermissions.mockResolvedValue(PERMS);
    mocked.updateCustomerPermissions.mockResolvedValue({ ...PERMS, callInEnabled: true });
    renderAt(<PermissionsTab customer={CUSTOMER} />);

    expect(screen.getByText('Loading permissions…')).toBeInTheDocument();
    const callIn = await screen.findByRole('switch', { name: 'Call-In' });
    expect(callIn).toHaveAttribute('aria-checked', 'false');
    expect(screen.getByText(/by admin$/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save Permissions' })).toBeDisabled();

    await userEvent.click(callIn);
    expect(callIn).toHaveAttribute('aria-checked', 'true');
    await userEvent.click(screen.getByRole('button', { name: 'Save Permissions' }));

    await waitFor(() => expect(mocked.updateCustomerPermissions).toHaveBeenCalledWith(1, expect.objectContaining({ callInEnabled: true, teaserEnabled: false, updatedBy: 'agent03' })));
    expect(await screen.findByText('Permissions saved.')).toBeInTheDocument();
  });

  it('shows why permissions were refused', async () => {
    mocked.getCustomerPermissions.mockResolvedValue(PERMS);
    mocked.updateCustomerPermissions.mockRejectedValue(httpError(403));
    renderAt(<PermissionsTab customer={CUSTOMER} />);

    await userEvent.click(await screen.findByRole('switch', { name: 'Account Locked' }));
    await userEvent.click(screen.getByRole('button', { name: 'Save Permissions' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('You are not allowed to make this change.');
  });

  it('falls back to the defaults when the permissions cannot be loaded', async () => {
    mocked.getCustomerPermissions.mockRejectedValue(httpError(500));
    renderAt(<PermissionsTab customer={CUSTOMER} />);

    expect(await screen.findByRole('switch', { name: 'Web Sports' })).toHaveAttribute('aria-checked', 'true');
    expect(screen.queryByText(/Last updated/)).not.toBeInTheDocument();
  });

  it('cannot be changed by a read-only login', async () => {
    asReadOnly();
    mocked.getCustomerPermissions.mockResolvedValue(PERMS);
    renderAt(<PermissionsTab customer={CUSTOMER} />);

    expect(await screen.findByRole('switch', { name: 'Casino' })).toBeDisabled();
  });
});

describe('FreePlayTab', () => {
  const AWARD = {
    id: 1, customerId: 1, amount: 20, description: 'Promo', issuedAt: '2026-12-01T10:00:00Z', issuedBy: 'agent03',
    expiresAt: '2026-12-31T10:00:00Z', isRedeemed: false, redeemedAmount: 0,
  };

  it('totals active awards and lists redeemed ones', async () => {
    mocked.getCustomerFreePlay.mockResolvedValue([AWARD, { ...AWARD, id: 2, amount: 10, isRedeemed: true, redeemedAmount: 10, expiresAt: undefined }] as never);
    renderAt(<FreePlayTab customer={CUSTOMER} />);

    expect(screen.getByText('Loading…')).toBeInTheDocument();
    expect(await screen.findByText('Redeemed $10.00')).toBeInTheDocument();
    expect(screen.getByText('Active')).toBeInTheDocument();
    expect(screen.getByText('$20.00', { selector: 'p' })).toBeInTheDocument();
    expect(screen.getByText('$25.00')).toBeInTheDocument();
    expect(screen.getByText('—')).toBeInTheDocument();
  });

  it('says when there are no awards', async () => {
    mocked.getCustomerFreePlay.mockResolvedValue([]);
    renderAt(<FreePlayTab customer={CUSTOMER} />);
    expect(await screen.findByText('No free play awards found.')).toBeInTheDocument();
  });

  it('awards free play, with no expiry when none is given', async () => {
    mocked.getCustomerFreePlay.mockResolvedValue([]);
    mocked.awardFreePlay.mockResolvedValue(AWARD as never);
    renderAt(<FreePlayTab customer={CUSTOMER} />);

    await userEvent.clear(screen.getByLabelText('Amount'));
    await userEvent.type(screen.getByLabelText('Amount'), '15');
    await userEvent.type(screen.getByLabelText('Description'), 'Welcome');
    await userEvent.click(screen.getByRole('button', { name: 'Award Free Play' }));

    await waitFor(() => expect(mocked.awardFreePlay).toHaveBeenCalledWith(1, { amount: 15, description: 'Welcome', expiresAt: undefined, issuedBy: 'agent03' }));
    expect(await screen.findByText('Free play awarded.')).toBeInTheDocument();
  });

  it('sends the expiry when one is given', async () => {
    mocked.getCustomerFreePlay.mockResolvedValue([]);
    mocked.awardFreePlay.mockResolvedValue(AWARD as never);
    renderAt(<FreePlayTab customer={CUSTOMER} />);

    await userEvent.clear(screen.getByLabelText('Amount'));
    await userEvent.type(screen.getByLabelText('Amount'), '5');
    await userEvent.type(screen.getByLabelText('Description'), 'Bonus');
    fireEvent.change(screen.getByLabelText('Expires At (optional)'), { target: { value: '2026-12-31T23:00' } });
    await userEvent.click(screen.getByRole('button', { name: 'Award Free Play' }));

    await waitFor(() => expect(mocked.awardFreePlay).toHaveBeenCalledWith(1, expect.objectContaining({ expiresAt: '2026-12-31T23:00' })));
  });

  it('requires a positive amount and a description, and shows a refusal', async () => {
    mocked.getCustomerFreePlay.mockResolvedValue([]);
    mocked.awardFreePlay.mockRejectedValue(httpError(400, { error: 'Free play is disabled for this customer.' }));
    renderAt(<FreePlayTab customer={CUSTOMER} />);

    fireEvent.submit(screen.getByRole('button', { name: 'Award Free Play' }).closest('form')!);
    expect(await screen.findByText('Amount must be positive')).toBeInTheDocument();
    expect(screen.getByText('Description is required')).toBeInTheDocument();

    await userEvent.clear(screen.getByLabelText('Amount'));
    await userEvent.type(screen.getByLabelText('Amount'), '5');
    await userEvent.type(screen.getByLabelText('Description'), 'x');
    await userEvent.click(screen.getByRole('button', { name: 'Award Free Play' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Free play is disabled for this customer.');
  });
});

describe('CommentsTab', () => {
  const COMMENT = { id: 1, customerId: 1, body: 'Called in', visibleToAgent: true, visibleToCustomer: false, createdBy: 'agent03', createdAt: '2026-12-01T10:00:00Z' };

  it('lists comments with their visibility, and can include customer-visible ones', async () => {
    mocked.getCustomerComments.mockImplementation(async (_id, all) =>
      (all ? [COMMENT, { ...COMMENT, id: 2, body: 'Promo sent', visibleToAgent: false, visibleToCustomer: true }] : [COMMENT]) as never);
    renderAt(<CommentsTab customer={CUSTOMER} />);

    expect(await screen.findByText('Called in')).toBeInTheDocument();
    expect(screen.getByText('Agent')).toBeInTheDocument();
    await userEvent.click(screen.getByLabelText('Include customer-visible'));

    expect(await screen.findByText('Promo sent')).toBeInTheDocument();
    expect(screen.getByText('Customer')).toBeInTheDocument();
    expect(mocked.getCustomerComments).toHaveBeenLastCalledWith(1, true);
  });

  it('says when there are no comments', async () => {
    mocked.getCustomerComments.mockResolvedValue([]);
    renderAt(<CommentsTab customer={CUSTOMER} />);
    expect(await screen.findByText('No comments yet.')).toBeInTheDocument();
  });

  it('posts a comment with its visibility', async () => {
    mocked.getCustomerComments.mockResolvedValue([]);
    mocked.addCustomerComment.mockResolvedValue(COMMENT as never);
    renderAt(<CommentsTab customer={CUSTOMER} />);

    await userEvent.type(screen.getByLabelText('Comment'), 'Limit raised');
    await userEvent.click(screen.getByLabelText('Visible to customer'));
    await userEvent.click(screen.getByRole('button', { name: 'Post Comment' }));

    await waitFor(() => expect(mocked.addCustomerComment).toHaveBeenCalledWith(1, {
      body: 'Limit raised', visibleToAgent: true, visibleToCustomer: true, createdBy: 'agent03',
    }));
    await waitFor(() => expect(screen.getByLabelText('Comment')).toHaveValue(''));
  });

  it('refuses an empty comment and shows a refused post', async () => {
    mocked.getCustomerComments.mockResolvedValue([]);
    mocked.addCustomerComment.mockRejectedValue(httpError(403));
    renderAt(<CommentsTab customer={CUSTOMER} />);

    await userEvent.click(screen.getByRole('button', { name: 'Post Comment' }));
    expect(await screen.findByText('Comment cannot be empty')).toBeInTheDocument();

    await userEvent.type(screen.getByLabelText('Comment'), 'x');
    await userEvent.click(screen.getByRole('button', { name: 'Post Comment' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('You are not allowed to make this change.');
  });
});

describe('CustomerDashboardPage', () => {
  function renderDashboard(at = '/customers/1'): void {
    renderAt(<CustomerDashboardPage />, { path: '/customers/:id', at });
  }

  it('opens every tab', async () => {
    mocked.getCustomer.mockResolvedValue(CUSTOMER);
    mocked.getTransactionsByCustomer.mockResolvedValue(paged([]));
    mocked.getCustomerPermissions.mockResolvedValue({ updatedAt: '2026-12-01T10:00:00Z', updatedBy: 'x' } as CustomerPermissions);
    mocked.getCustomerFreePlay.mockResolvedValue([]);
    mocked.getCustomerComments.mockResolvedValue([]);
    mocked.getCustomerWagerLimits.mockReturnValue(new Promise(() => {}));
    mocked.getCustomerCasinoLimits.mockReturnValue(new Promise(() => {}));
    renderDashboard();

    await userEvent.click(await screen.findByRole('button', { name: 'Transactions' }));
    expect(await screen.findByText('No transactions found.')).toBeInTheDocument();
    expect(mocked.getTransactionsByCustomer).toHaveBeenCalledWith(1, 1, 25);
    await userEvent.click(screen.getByRole('button', { name: 'Permissions' }));
    expect(await screen.findByRole('button', { name: 'Save Permissions' })).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Free Play' }));
    expect(await screen.findByText('No free play awards found.')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Comments' }));
    expect(await screen.findByText('No comments yet.')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Personal' }));
    expect(screen.getByLabelText('Phone')).toBeInTheDocument();
  });

  it('shows why a suspension was refused', async () => {
    mocked.getCustomer.mockResolvedValue(CUSTOMER);
    mocked.suspendCustomer.mockRejectedValue(httpError(409, { title: 'The customer has pending wagers.' }));
    renderDashboard();

    await userEvent.click(await screen.findByRole('button', { name: 'Suspend Customer' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('The customer has pending wagers.');
  });

  it('shows why an activation was refused', async () => {
    mocked.getCustomer.mockResolvedValue(makeCustomer({ status: 'Suspended' }));
    mocked.activateCustomer.mockRejectedValue(httpError(500));
    renderDashboard();

    await userEvent.click(await screen.findByRole('button', { name: 'Activate Customer' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('The customer status was not changed.');
  });

  it('does not ask for a customer whose id is not a number', async () => {
    renderDashboard('/customers/abc');
    expect(await screen.findByText('Customer not found.')).toBeInTheDocument();
    expect(mocked.getCustomer).not.toHaveBeenCalled();
  });
});

describe('CreateCustomerPage', () => {
  async function fillRequired(): Promise<void> {
    await userEvent.type(screen.getByLabelText('Login Name *'), 'newbie');
  }

  it('creates a customer under the signed-in agent and opens it', async () => {
    mocked.createCustomer.mockResolvedValue(makeCustomer({ id: 42 }));
    renderAt(<CreateCustomerPage />, { path: '/customers/new', at: '/customers/new' });

    expect(screen.queryByLabelText('Agent *')).not.toBeInTheDocument();
    await fillRequired();
    await userEvent.type(screen.getByLabelText('Email'), 'n@b.co');
    await userEvent.selectOptions(screen.getByLabelText('Odds Format'), 'Decimal');
    await userEvent.click(screen.getByRole('button', { name: 'Create Customer' }));

    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent('/customers/42'));
    expect(mocked.createCustomer).toHaveBeenCalledWith(expect.objectContaining({
      loginName: 'newbie', agentId: 3, email: 'n@b.co', oddsFormat: 'Decimal', creditLimit: 500, createdBy: 'agent03',
    }));
  });

  it('has a login without an agent pick the agent', async () => {
    signIn({ roles: ['Admin'], userType: 'Employee', agentId: null, loginName: 'admin' });
    mocked.listAgents.mockResolvedValue([{ id: 3, loginName: 'agent03', name: 'Third' }, { id: 4, loginName: 'agent04' }] as never);
    mocked.createCustomer.mockResolvedValue(makeCustomer({ id: 7 }));
    renderAt(<CreateCustomerPage />, { path: '/customers/new', at: '/customers/new' });

    await fillRequired();
    await userEvent.click(screen.getByRole('button', { name: 'Create Customer' }));
    expect(await screen.findByText('Select an agent')).toBeInTheDocument();

    await userEvent.selectOptions(screen.getByLabelText('Agent *'), await screen.findByRole('option', { name: 'agent04' }));
    expect(screen.getByRole('option', { name: 'agent03 — Third' })).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Create Customer' }));
    await waitFor(() => expect(mocked.createCustomer).toHaveBeenCalledWith(expect.objectContaining({ agentId: 4 })));
  });

  it('validates the login, email and limits', async () => {
    renderAt(<CreateCustomerPage />, { path: '/customers/new', at: '/customers/new' });
    await userEvent.type(screen.getByLabelText('Login Name *'), 'a b');
    await userEvent.type(screen.getByLabelText('Email'), 'not-an-email');
    await userEvent.clear(screen.getByLabelText('Credit Limit'));
    await userEvent.type(screen.getByLabelText('Credit Limit'), '-5');
    fireEvent.submit(screen.getByRole('button', { name: 'Create Customer' }).closest('form')!);

    expect(await screen.findByText("Only letters, digits, '.', '_' and '-'")).toBeInTheDocument();
    expect(screen.getByText('Invalid email')).toBeInTheDocument();
    expect(screen.getByText(/greater than or equal to 0/i)).toBeInTheDocument();
    expect(mocked.createCustomer).not.toHaveBeenCalled();
  });

  it('shows why the customer was refused instead of the HTTP status', async () => {
    mocked.createCustomer.mockRejectedValue(httpError(409, { title: "Login name 'newbie' is already taken." }));
    renderAt(<CreateCustomerPage />, { path: '/customers/new', at: '/customers/new' });
    await fillRequired();
    await userEvent.click(screen.getByRole('button', { name: 'Create Customer' }));

    expect(await screen.findByRole('alert')).toHaveTextContent("Login name 'newbie' is already taken.");
  });

  it('cancels back to the customers', async () => {
    renderAt(<CreateCustomerPage />, { path: '/customers/new', at: '/customers/new' });
    await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(screen.getByTestId('location')).toHaveTextContent('/customers');
  });
});

describe('AgentHierarchyPage', () => {
  it('draws the tree of agents', async () => {
    mocked.getAgentHierarchy.mockResolvedValue({
      id: 1, loginName: 'master01', name: 'Top', agentType: 'Master', children: [
        { id: 3, loginName: 'agent03', agentType: 'Agent', children: [{ id: 9, loginName: 'sub09', agentType: 'SubAgent', children: [] }] },
      ],
    } as never);
    renderAt(<AgentHierarchyPage />, { path: '/agents/:id/hierarchy', at: '/agents/1/hierarchy' });

    expect(screen.getByText('Loading...')).toBeInTheDocument();
    expect(await screen.findByText('master01')).toBeInTheDocument();
    expect(screen.getByText('(Top)')).toBeInTheDocument();
    expect(screen.getByText('sub09')).toBeInTheDocument();
    expect(screen.getByText('SubAgent')).toHaveClass('bg-gray-100');
  });

  it('reports a failed load', async () => {
    mocked.getAgentHierarchy.mockRejectedValue(httpError(500));
    renderAt(<AgentHierarchyPage />, { path: '/agents/:id/hierarchy', at: '/agents/1/hierarchy' });
    expect(await screen.findByText('Failed to load hierarchy.')).toBeInTheDocument();
  });

  it('does not ask for an agent whose id is not a number', () => {
    renderAt(<AgentHierarchyPage />, { path: '/agents/:id/hierarchy', at: '/agents/x/hierarchy' });
    expect(mocked.getAgentHierarchy).not.toHaveBeenCalled();
  });
});

describe('CustomerListPage', () => {
  it('tells an agent login without an agent id that there is nothing to list', () => {
    signIn({ roles: ['Agent'], agentId: null });
    renderAt(<CustomerListPage />, { path: '/customers', at: '/customers' });

    expect(screen.getByText('There are no customers for this login to list.')).toBeInTheDocument();
    expect(mocked.getCustomersByAgent).not.toHaveBeenCalled();
  });

  it('pages through customers', async () => {
    mocked.getCustomersByAgent.mockImplementation(async (_agent, page = 1) =>
      paged([makeCustomer({ id: page, loginName: `p${page}`, alternateLoginName: 'alt' })], { page, totalPages: 2, totalCount: 2, hasPrevious: page === 2, hasNext: page === 1 }));
    renderAt(<CustomerListPage />, { path: '/customers', at: '/customers' });

    expect(await screen.findByText('Page 1 of 2')).toBeInTheDocument();
    expect(screen.getByText('2 customers total')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Next' }));
    expect(await screen.findByText('p2')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Previous' }));
    expect(await screen.findByText('p1')).toBeInTheDocument();
  });

  it('reports a failed load', async () => {
    mocked.getCustomersByAgent.mockRejectedValue(httpError(500));
    renderAt(<CustomerListPage />, { path: '/customers', at: '/customers' });
    expect(await screen.findByText('Failed to load customers.')).toBeInTheDocument();
  });

  it('says 1 customer, not 1 customers', async () => {
    mocked.getCustomersByAgent.mockResolvedValue(paged([makeCustomer({ status: 'Suspended' })]));
    renderAt(<CustomerListPage />, { path: '/customers', at: '/customers' });
    expect(await screen.findByText('1 customer total')).toBeInTheDocument();
    expect(screen.getByText('Suspended')).toHaveClass('bg-red-100');
  });
});
