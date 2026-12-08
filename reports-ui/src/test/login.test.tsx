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
  await userEvent.type(screen.getByLabelText('Username'), login);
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

  it.each([
    [400, 'Wrong login or password.'],
    [429, 'Too many attempts; wait a moment and retry.'],
    [503, 'Sign-in failed; please retry.'],
  ])('answers a %s with the right message', async (status, message) => {
    vi.mocked(axios.post).mockRejectedValue(httpError(status));
    renderAt('/login');
    await signIn();

    expect(await screen.findByRole('alert')).toHaveTextContent(message);
    expect(readSession()).toBeNull();
  });

  it('asks to retry when the service cannot be reached', async () => {
    vi.mocked(axios.post).mockRejectedValue(new Error('Network Error'));
    renderAt('/login');
    await signIn();

    expect(await screen.findByRole('alert')).toHaveTextContent('Sign-in failed; please retry.');
  });

  it('keeps no token when the answer is not a token it can read', async () => {
    vi.mocked(axios.post).mockResolvedValue({ data: { accessToken: 'not-a-token' } });
    renderAt('/login');
    await signIn();

    expect(await screen.findByRole('alert')).toHaveTextContent('The sign-in answer could not be read; please retry.');
    expect(localStorage.length).toBe(0);
  });

  it('trims the login, and needs both fields before it can sign in', async () => {
    vi.mocked(axios.post).mockResolvedValue({ data: { accessToken: fakeToken(AGENT_CLAIMS) } });
    renderAt('/login');
    const button = screen.getByRole('button', { name: 'Sign in' });
    expect(button).toBeDisabled();
    await userEvent.type(screen.getByLabelText('Username'), '   ');
    await userEvent.type(screen.getByLabelText('Password'), 'x');
    expect(button).toBeDisabled();

    await userEvent.clear(screen.getByLabelText('Username'));
    await userEvent.type(screen.getByLabelText('Username'), '  demomaster  ');
    await userEvent.click(button);
    expect(vi.mocked(axios.post)).toHaveBeenCalledWith('/api/auth/login', { loginName: 'demomaster', password: 'x' });
  });

  it('shows it is signing in and blocks a second attempt', async () => {
    vi.mocked(axios.post).mockReturnValue(new Promise(() => {}));
    renderAt('/login');
    await signIn();

    expect(screen.getByRole('button', { name: 'Signing in...' })).toBeDisabled();
  });
});
