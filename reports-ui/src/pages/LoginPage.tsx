import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import axios, { isAxiosError } from 'axios';
import { canViewReports, decodeSession, saveToken } from '../lib/session';

interface LoginResponse {
  accessToken: string;
}

export default function LoginPage() {
  const navigate = useNavigate();
  const [loginName, setLoginName] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const signIn = async (event: React.FormEvent) => {
    event.preventDefault();
    setError(null);
    setBusy(true);
    try {
      const { data } = await axios.post<LoginResponse>('/api/auth/login', { loginName: loginName.trim(), password });
      const session = decodeSession(data.accessToken);
      if (!session) {
        setError('The sign-in answer could not be read; please retry.');
      } else if (!canViewReports(session)) {
        setError('This login cannot view reports.');
      } else {
        saveToken(data.accessToken);
        navigate('/wagers', { replace: true });
      }
    } catch (failure) {
      const status = isAxiosError(failure) ? failure.response?.status : undefined;
      setError(status === 400 || status === 401
        ? 'Wrong login or password.'
        : status === 429
          ? 'Too many attempts; wait a moment and retry.'
          : 'Sign-in failed; please retry.');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="flex min-h-screen items-center justify-center bg-gray-100 px-4">
      <form onSubmit={signIn} className="w-full max-w-sm rounded-xl bg-white p-8 shadow-md space-y-4">
        <h1 className="text-center text-2xl font-bold text-gray-900">COG Reports</h1>
        <div>
          <label htmlFor="login-name" className="block text-sm font-medium text-gray-700 mb-1">Login</label>
          <input
            id="login-name"
            autoComplete="username"
            value={loginName}
            onChange={(e) => setLoginName(e.target.value)}
            className="w-full border border-gray-300 rounded-md px-3 py-2 text-sm"
          />
        </div>
        <div>
          <label htmlFor="password" className="block text-sm font-medium text-gray-700 mb-1">Password</label>
          <input
            id="password"
            type="password"
            autoComplete="current-password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            className="w-full border border-gray-300 rounded-md px-3 py-2 text-sm"
          />
        </div>
        {error && <p role="alert" className="text-sm text-red-600">{error}</p>}
        <button
          type="submit"
          disabled={busy || loginName.trim() === '' || password === ''}
          className="w-full bg-slate-700 text-white px-5 py-2 rounded-md text-sm font-medium hover:bg-slate-800 disabled:opacity-50"
        >
          {busy ? 'Signing in...' : 'Sign in'}
        </button>
      </form>
    </div>
  );
}
