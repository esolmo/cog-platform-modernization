/* eslint-disable react-refresh/only-export-components -- test helpers, never hot-reloaded */
import type { ReactElement } from 'react';
import { render, type RenderResult } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { AxiosError, AxiosHeaders } from 'axios';
import { useAuthStore } from '../stores/authStore';
import type { Agent, Customer, PagedResult } from '../types/accounts';

/** An axios failure with the given status and body, as the API layer would throw it. */
export function httpError(status: number, data: unknown = {}): AxiosError {
  const headers = new AxiosHeaders();
  return new AxiosError('failed', String(status), { headers }, null, {
    status, statusText: '', headers, config: { headers }, data,
  });
}

export function paged<T>(items: T[], extra: Partial<PagedResult<T>> = {}): PagedResult<T> {
  return {
    items, totalCount: items.length, page: 1, pageSize: 25, totalPages: 1,
    hasPrevious: false, hasNext: false, ...extra,
  } as PagedResult<T>;
}

export function makeCustomer(overrides: Partial<Customer> = {}): Customer {
  return {
    id: 1, loginName: 'player01', agentId: 3, agentLoginName: 'agent03', status: 'Active',
    oddsFormat: 'American', instantActionEnabled: true, createdAt: '2024-01-01T00:00:00Z',
    alternateLoginName: undefined, email: undefined, phone: undefined,
    balance: {
      creditLimit: 1000, wagerLimit: 500, currentBalance: -200, availableCredit: 800,
      pendingWagerBalance: 0, pendingWagerCount: 0, freePlayBalance: 25, hardCreditLimit: 1500,
    },
    ...overrides,
  } as Customer;
}

export function makeAgent(overrides: Partial<Agent> = {}): Agent {
  return {
    id: 3, loginName: 'agent03', name: 'Third', agentType: 'Agent', parentAgentId: 1, parentLoginName: 'master01',
    creditLimitMax: 10000, wagerLimitMax: 2000, commissionType: 'WeeklyProfit', commissionRate: 50,
    isActive: true, customerCount: 4, subAgentCount: 1, createdAt: '2024-01-01T00:00:00Z',
    ...overrides,
  } as Agent;
}

type Login = { roles: string[]; userType?: string; permissions?: string[]; agentId?: number | null; loginName?: string };

/** Signs in as an agent login (by role) or as staff (Employee) with permissions. */
export function signIn({ roles, userType = 'Agent', permissions = [], agentId = 3, loginName = 'tester' }: Login): void {
  useAuthStore.getState().setTokens('access', 'refresh');
  useAuthStore.getState().setUser(agentId, loginName, roles, userType, permissions);
}

/** Shows where the router is, so a test can assert on navigation. */
function LocationProbe(): ReactElement {
  const location = useLocation();
  return <div data-testid="location">{location.pathname + location.search}</div>;
}

/** Renders an element at a route, with a fresh query client and a probe of the current path. */
export function renderAt(
  element: ReactElement,
  { path = '/', at = '/' }: { path?: string; at?: string } = {},
): RenderResult & { client: QueryClient } {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } });
  const result = render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[at]}>
        <Routes>
          <Route path={path} element={element} />
          <Route path="*" element={null} />
        </Routes>
        <LocationProbe />
      </MemoryRouter>
    </QueryClientProvider>,
  );
  return { ...result, client };
}
