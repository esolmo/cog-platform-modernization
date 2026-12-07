import axios, { type AxiosError, type InternalAxiosRequestConfig } from 'axios';
import { useAuthStore } from '../store/authStore';

export const apiClient = axios.create({
  baseURL: '/api',
  headers: { 'Content-Type': 'application/json' },
});

apiClient.interceptors.request.use((config) => {
  const token = useAuthStore.getState().accessToken;
  if (token) config.headers.Authorization = `Bearer ${token}`;
  return config;
});

// One refresh at a time. auth-service rotates refresh tokens and treats a reused one as stolen,
// so requests that fail together wait for the same refresh instead of each sending their own.
let refreshInFlight: Promise<string> | null = null;

export function refreshAccessToken(refreshToken: string): Promise<string> {
  refreshInFlight ??= axios
    .post<{ accessToken: string; refreshToken: string }>('/api/auth/refresh', { refreshToken })
    .then(({ data }) => {
      // Signed out (or in again) while the refresh was out: storing its tokens would bring
      // that session back half-way. The request fails instead.
      if (useAuthStore.getState().refreshToken !== refreshToken) throw new Error('The session ended during the refresh.');
      useAuthStore.getState().setTokens(data.accessToken, data.refreshToken);
      return data.accessToken;
    })
    .finally(() => {
      refreshInFlight = null;
    });
  return refreshInFlight;
}

// An expired access token is refreshed once and the request retried. When nothing can help
// (no refresh token, the refresh refused, or the retried request refused again), the admin
// signs in again. Before, a failed refresh left the requests queued behind it waiting forever.
apiClient.interceptors.response.use(
  (response) => response,
  async (error: AxiosError) => {
    const original = error.config as (InternalAxiosRequestConfig & { _retry?: boolean }) | undefined;
    if (error.response?.status !== 401 || !original) return Promise.reject(error);

    const refreshToken = useAuthStore.getState().refreshToken;
    if (original._retry || !refreshToken) {
      useAuthStore.getState().clearAuth();
      return Promise.reject(error);
    }

    original._retry = true;
    let accessToken: string;
    try {
      accessToken = await refreshAccessToken(refreshToken);
    } catch {
      useAuthStore.getState().clearAuth();
      return Promise.reject(error);
    }
    original.headers.Authorization = `Bearer ${accessToken}`;
    return apiClient(original);
  },
);
