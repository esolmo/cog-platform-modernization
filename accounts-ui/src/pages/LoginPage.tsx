import { useForm } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { z } from 'zod';
import { useNavigate, useLocation } from 'react-router-dom';
import { useAuthStore } from '../stores/authStore';
import apiClient from '../api/client';
import { isAxiosError } from 'axios';

const loginSchema = z.object({
  loginName: z.string().min(1, 'Login name is required'),
  password:  z.string().min(1, 'Password is required'),
});

type LoginFormData = z.infer<typeof loginSchema>;

/** auth-service AuthTokenResponse (the fields this app uses). */
interface LoginResponse {
  accessToken: string;
  refreshToken: string;
  domainEntityId: number | null;
  loginName: string;
  roles: string[];
  userType: string;
  permissions?: string[];
}

export default function LoginPage() {
  const navigate  = useNavigate();
  const location  = useLocation();
  const { setTokens, setUser } = useAuthStore();
  const from      = (location.state as { from?: Location })?.from?.pathname ?? '/customers';

  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<LoginFormData>({ resolver: zodResolver(loginSchema) });

  const onSubmit = async (data: LoginFormData) => {
    try {
      const response = await apiClient.post('/auth/login', data);
      const { accessToken, refreshToken, domainEntityId, loginName, roles, userType, permissions } =
        response.data as LoginResponse;

      setTokens(accessToken, refreshToken);
      // Staff logins have no agent: their domain id is not an agent id.
      setUser(userType === 'Agent' ? domainEntityId : null, loginName, roles, userType, permissions ?? []);

      navigate(from, { replace: true });
    } catch (error) {
      const refused = isAxiosError(error) && error.response?.status === 401;
      setError('root', {
        message: refused ? 'Invalid credentials. Please try again.' : 'Could not sign in right now. Please try again.',
      });
    }
  };

  return (
    <div className="min-h-screen flex items-center justify-center bg-gray-900 px-4">
      <div className="bg-white rounded-xl shadow-2xl p-10 w-full max-w-md">
        <h1 className="text-2xl font-bold text-gray-900 mb-2">COG Accounts</h1>
        <p className="text-sm text-gray-500 mb-8">Sign in to your accounts dashboard</p>

        <form onSubmit={handleSubmit(onSubmit)} className="space-y-5">
          <div>
            <label htmlFor="loginName" className="block text-sm font-medium text-gray-700 mb-1">Username</label>
            <input
              id="loginName"
              {...register('loginName')}
              autoComplete="username"
              className="w-full border border-gray-300 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-500"
            />
            {errors.loginName && <p className="text-red-500 text-xs mt-1">{errors.loginName.message}</p>}
          </div>

          <div>
            <label htmlFor="password" className="block text-sm font-medium text-gray-700 mb-1">Password</label>
            <input
              id="password"
              type="password"
              {...register('password')}
              autoComplete="current-password"
              className="w-full border border-gray-300 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-500"
            />
            {errors.password && <p className="text-red-500 text-xs mt-1">{errors.password.message}</p>}
          </div>

          {errors.root && <p role="alert" className="text-red-500 text-sm">{errors.root.message}</p>}

          <button
            type="submit"
            disabled={isSubmitting}
            className="w-full bg-indigo-600 hover:bg-indigo-700 disabled:opacity-50 text-white font-medium py-2 rounded-lg text-sm transition-colors"
          >
            {isSubmitting ? 'Signing in...' : 'Sign in'}
          </button>
        </form>
      </div>
    </div>
  );
}
