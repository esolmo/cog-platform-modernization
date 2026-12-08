'use strict'

import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { useMutation } from '@tanstack/react-query'
import { useNavigate } from 'react-router-dom'
import { isAxiosError } from 'axios'
import { apiClient } from '@/api/client'
import { useAuthStore } from '@/stores/authStore'

const schema = z.object({
  loginName: z.string().min(1, 'Username is required'),
  password: z.string().min(1, 'Password is required'),
})

type FormValues = z.infer<typeof schema>

interface LoginResponse {
  accessToken: string
  refreshToken: string
  userId: number
  domainEntityId: number | null
  loginName: string
  roles: string[]
  userType: string
  permissions?: string[]
}

export function LoginPage(): React.ReactElement {
  const navigate = useNavigate()
  const login = useAuthStore((s) => s.login)

  const {
    register,
    handleSubmit,
    formState: { errors },
  } = useForm<FormValues>({ resolver: zodResolver(schema) })

  const mutation = useMutation({
    mutationFn: (values: FormValues) =>
      apiClient.post<LoginResponse>('/auth/login', values).then((r) => r.data),
    onSuccess: (data) => {
      // The domain id is an agent id on an agent login and a customer id on a customer (player)
      // login; staff have neither.
      const agentId = data.userType === 'Agent' ? data.domainEntityId : null
      const customerId = data.userType === 'Customer' ? data.domainEntityId : null
      login(data.accessToken, data.refreshToken, agentId, data.loginName, data.roles, data.userType, data.permissions ?? [], customerId)
      navigate('/sports', { replace: true })
    },
  })

  return (
    <div className="min-h-screen flex items-center justify-center bg-gray-900 px-4">
      <div className="bg-white rounded-xl shadow-2xl p-10 w-full max-w-md">
        <h1 className="text-2xl font-bold text-gray-900 mb-2">COG Betting</h1>
        <p className="text-sm text-gray-500 mb-8">Sign in to your betting account</p>

        <form onSubmit={handleSubmit((v) => mutation.mutate(v))} className="space-y-5">
          <div>
            <label htmlFor="loginName" className="block text-sm font-medium text-gray-700 mb-1">Username</label>
            <input
              id="loginName"
              type="text"
              autoComplete="username"
              {...register('loginName')}
              className="w-full border border-gray-300 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-500"
            />
            {errors.loginName && <p className="text-red-500 text-xs mt-1">{errors.loginName.message}</p>}
          </div>

          <div>
            <label htmlFor="password" className="block text-sm font-medium text-gray-700 mb-1">Password</label>
            <input
              id="password"
              type="password"
              autoComplete="current-password"
              {...register('password')}
              className="w-full border border-gray-300 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-500"
            />
            {errors.password && <p className="text-red-500 text-xs mt-1">{errors.password.message}</p>}
          </div>

          {mutation.isError && (
            <p role="alert" className="text-red-500 text-sm">
              {isAxiosError(mutation.error) && mutation.error.response?.status === 401
                ? 'Invalid credentials. Please try again.'
                : 'Could not sign in right now. Please try again.'}
            </p>
          )}

          <button
            type="submit"
            disabled={mutation.isPending}
            className="w-full bg-indigo-600 hover:bg-indigo-700 disabled:opacity-50 text-white font-medium py-2 rounded-lg text-sm transition-colors"
          >
            {mutation.isPending ? 'Signing in...' : 'Sign in'}
          </button>
        </form>
      </div>
    </div>
  )
}
