import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { z } from 'zod';
import { useMutation } from '@tanstack/react-query';
import { useLocation, useNavigate } from 'react-router-dom';
import { isAxiosError } from 'axios';
import { lotteryApi } from '../api/lottery';
import { useAuthStore } from '../stores/authStore';

const schema = z.object({
  loginName: z.string().trim().min(1, 'Username is required'),
  password: z.string().min(1, 'Password is required'),
});
type FormValues = z.infer<typeof schema>;

/** Only same-app paths are followed after login (no open redirect). */
function safeReturnPath(from: unknown): string {
  return typeof from === 'string' && from.startsWith('/') && !from.startsWith('//') && from !== '/login' ? from : '/games';
}

export default function LoginPage() {
  const navigate = useNavigate();
  const location = useLocation();
  const login = useAuthStore((s) => s.login);
  const [error, setError] = useState<string | null>(null);
  const { register, handleSubmit, formState: { errors } } = useForm<FormValues>({ resolver: zodResolver(schema) });

  const mutation = useMutation({
    mutationFn: (values: FormValues) => lotteryApi.login(values.loginName, values.password),
    onSuccess: (data) => {
      login(data.accessToken, data.refreshToken, data.loginName, data.roles, data.userType ?? null, data.permissions ?? []);
      navigate(safeReturnPath((location.state as { from?: unknown } | null)?.from), { replace: true });
    },
    onError: (err) => {
      setError(isAxiosError(err) && (err.response?.status === 401 || err.response?.status === 400)
        ? 'Wrong username or password.'
        : 'Login failed; please try again.');
    },
  });

  return (
    <div className="min-h-screen flex items-center justify-center bg-gray-900 px-4">
      <div className="bg-white rounded-xl shadow-2xl p-10 w-full max-w-md">
        <h1 className="text-2xl font-bold text-gray-900 mb-2">COG Lottery</h1>
        <p className="text-sm text-gray-500 mb-8">Sign in to your lottery account</p>

        <form onSubmit={handleSubmit((v) => { setError(null); mutation.mutate(v); })} className="space-y-5" noValidate>
          <div>
            <label htmlFor="loginName" className="block text-sm font-medium text-gray-700 mb-1">Username</label>
            <input id="loginName" autoComplete="username" {...register('loginName')}
              className="w-full border border-gray-300 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-500" />
            {errors.loginName && <p className="text-red-500 text-xs mt-1">{errors.loginName.message}</p>}
          </div>
          <div>
            <label htmlFor="password" className="block text-sm font-medium text-gray-700 mb-1">Password</label>
            <input id="password" type="password" autoComplete="current-password" {...register('password')}
              className="w-full border border-gray-300 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-500" />
            {errors.password && <p className="text-red-500 text-xs mt-1">{errors.password.message}</p>}
          </div>
          {error && <p role="alert" className="text-red-500 text-sm">{error}</p>}
          <button type="submit" disabled={mutation.isPending}
            className="w-full bg-indigo-600 hover:bg-indigo-700 disabled:opacity-50 text-white font-medium py-2 rounded-lg text-sm transition-colors">
            {mutation.isPending ? 'Signing in…' : 'Sign in'}
          </button>
        </form>
      </div>
    </div>
  );
}
