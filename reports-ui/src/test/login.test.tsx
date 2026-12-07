import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import axios, { AxiosError, AxiosHeaders } from 'axios';
import LoginPage from '../pages/LoginPage';
import RequireSession from '../components/RequireSession';
import { readSession, saveToken } from '../lib/session';
import { AGENT_CLAIMS, fakeToken } from './token';

vi.mock('axios', async (importOriginal) => {
  const actual = await importOriginal<typeof import('axios')>();
  return { ...actual, default: { ...actual.default, post: vi.fn() } };
});

function httpError(status: number): AxiosError {
  const headers = new AxiosHeaders();
  return new AxiosError('failed', String(status), { headers }, null, {
    status, statusText: '', headers, config: { headers }, data: {},
  });
}

function renderAt(path: string) {
  render(
    <MemoryRouter initialEntries={[path]}>
      <Routes>
        <Route path="/login" element={<LoginPage />} />
        <Route element={<RequireSession />}>
          <Route path="/wagers" element={<h2>Wager Activity</h2>} />
        </Route>
      </Routes>
    </MemoryRouter>,
  );
}

async function signIn(login = 'demomaster', password = 'P@ssw0rd!') {
  await userEvent.type(screen.getByLabelText('Login'), login);
  await userEvent.type(screen.getByLabelText('Password'), password);
  await userEvent.click(screen.getByRole('button', { name: 'Sign in' }));
}

describe('sign-in', () => {
  beforeEach(() => {
    localStorage.clear();
    vi.mocked(axios.post).mockReset();
  });

  it('sends a visitor without a token to the sign-in page', () => {
    renderAt('/wagers');

    expect(screen.getByRole('heading', { name: 'COG Reports' })).toBeInTheDocument();
  });

  it('lets a signed-in user through', () => {
    saveToken(fakeToken(AGENT_CLAIMS));
    renderAt('/wagers');

    expect(screen.getByRole('heading', { name: 'Wager Activity' })).toBeInTheDocument();
  });

  it('signs in, keeps the token and opens the reports', async () => {
    vi.mocked(axios.post).mockResolvedValue({ data: { accessToken: fakeToken(AGENT_CLAIMS) } });
    renderAt('/login');
    await signIn(' demomaster ');

    expect(await screen.findByRole('heading', { name: 'Wager Activity' })).toBeInTheDocument();
    expect(axios.post).toHaveBeenCalledWith('/api/auth/login', { loginName: 'demomaster', password: 'P@ssw0rd!' });
    expect(readSession()?.loginName).toBe('demomaster');
  });

  it('turns away a login without report permissions, keeping no token', async () => {
    vi.mocked(axios.post).mockResolvedValue({
      data: { accessToken: fakeToken({ login_name: 'betmaker1', user_type: 'Employee', permission: ['Wagers.Create'] }) },
    });
    renderAt('/login');
    await signIn('betmaker1');

    expect(await screen.findByRole('alert')).toHaveTextContent('This login cannot view reports.');
    expect(readSession()).toBeNull();
  });

  it('says when the login or password is wrong', async () => {
    vi.mocked(axios.post).mockRejectedValue(httpError(401));
    renderAt('/login');
    await signIn();

    expect(await screen.findByRole('alert')).toHaveTextContent('Wrong login or password.');
  });
});
