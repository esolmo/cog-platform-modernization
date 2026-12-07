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
    <div className="min-h-screen flex items-center justify-center bg-gray-50 px-4">
      <div className="w-full max-w-sm bg-white rounded-xl shadow p-8">
        <h1 className="text-2xl font-bold text-center text-indigo-700 mb-6">COG Lottery</h1>
        <form onSubmit={handleSubmit((v) => { setError(null); mutation.mutate(v); })} className="space-y-4" noValidate>
          <div>
            <label htmlFor="loginName" className="block text-sm font-medium text-gray-700">Username</label>
            <input id="loginName" autoComplete="username" {...register('loginName')}
              className="mt-1 w-full rounded-md border border-gray-300 px-3 py-2" />
            {errors.loginName && <p className="mt-1 text-xs text-red-600">{errors.loginName.message}</p>}
          </div>
          <div>
            <label htmlFor="password" className="block text-sm font-medium text-gray-700">Password</label>
            <input id="password" type="password" autoComplete="current-password" {...register('password')}
              className="mt-1 w-full rounded-md border border-gray-300 px-3 py-2" />
            {errors.password && <p className="mt-1 text-xs text-red-600">{errors.password.message}</p>}
          </div>
          {error && <p role="alert" className="text-sm text-red-600">{error}</p>}
          <button type="submit" disabled={mutation.isPending}
            className="w-full rounded-md bg-indigo-600 py-2 text-white font-medium hover:bg-indigo-700 disabled:opacity-50">
            {mutation.isPending ? 'Signing in…' : 'Sign in'}
          </button>
        </form>
      </div>
    </div>
  );
}
