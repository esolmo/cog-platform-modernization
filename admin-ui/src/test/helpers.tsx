/* eslint-disable react-refresh/only-export-components -- test helpers, never hot-reloaded */
import type { ReactElement } from 'react';
import { render, type RenderResult } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { AxiosError, AxiosHeaders } from 'axios';
import { useAuthStore } from '../store/authStore';
import type { RoleDto } from '../api/roles';
import type { UserDto, UserPagedResult } from '../api/users';

/** An axios failure with the given status and body, as the API layer would throw it. */
export function httpError(status: number, data: unknown = {}): AxiosError {
  const headers = new AxiosHeaders();
  return new AxiosError('failed', String(status), { headers }, null, {
    status, statusText: '', headers, config: { headers }, data,
  });
}

export function makeUser(overrides: Partial<UserDto> = {}): UserDto {
  return {
    id: 1, username: 'alice', email: 'alice@cog.test', firstName: 'Alice', lastName: 'Smith', isActive: true,
    maxAccessLevel: 'Standard', createdAt: '2026-01-01T00:00:00Z', lastLoginAt: null, roles: ['Cashier'],
    ...overrides,
  };
}

export function makeRole(overrides: Partial<RoleDto> = {}): RoleDto {
  return {
    id: 1, name: 'Cashier', description: 'Takes deposits', isActive: true, isSystemRole: false,
    permissions: [], userCount: 2, ...overrides,
  };
}

export function usersPage(items: UserDto[], extra: Partial<UserPagedResult> = {}): UserPagedResult {
  return { items, totalCount: items.length, page: 1, pageSize: 20, totalPages: 1, hasNext: false, hasPrevious: false, ...extra };
}

export function signIn(loginName = 'admin'): void {
  useAuthStore.getState().setTokens('access', 'refresh');
  useAuthStore.getState().setUser({
    id: 1, loginName, userType: 'Employee', domainEntityId: null, roles: ['Admin'], permissions: ['Admin.Users'],
  });
}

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
