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
    <div className="min-h-screen flex items-center justify-center bg-gray-900 px-4">
      <div className="bg-white rounded-xl shadow-2xl p-10 w-full max-w-md">
        <h1 className="text-2xl font-bold text-gray-900 mb-2">COG Reports</h1>
        <p className="text-sm text-gray-500 mb-8">Sign in to view reports</p>

        <form onSubmit={signIn} className="space-y-5">
          <div>
            <label htmlFor="login-name" className="block text-sm font-medium text-gray-700 mb-1">Username</label>
            <input
              id="login-name"
              autoComplete="username"
              value={loginName}
              onChange={(e) => setLoginName(e.target.value)}
              className="w-full border border-gray-300 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-500"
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
              className="w-full border border-gray-300 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-500"
            />
          </div>
          {error && <p role="alert" className="text-red-500 text-sm">{error}</p>}
          <button
            type="submit"
            disabled={busy || loginName.trim() === '' || password === ''}
            className="w-full bg-indigo-600 hover:bg-indigo-700 disabled:opacity-50 text-white font-medium py-2 rounded-lg text-sm transition-colors"
          >
            {busy ? 'Signing in...' : 'Sign in'}
          </button>
        </form>
      </div>
    </div>
  );
}
