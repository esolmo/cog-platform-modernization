import axios, { type AxiosError, type InternalAxiosRequestConfig } from 'axios';
import { useAuthStore } from '../stores/authStore';

const apiClient = axios.create({
  baseURL: '/api',
  headers: { 'Content-Type': 'application/json' },
});

apiClient.interceptors.request.use((config) => {
  const token = useAuthStore.getState().accessToken;
  if (token) {
    config.headers.Authorization = `Bearer ${token}`;
  }
  return config;
});

// One refresh at a time. auth-service rotates refresh tokens and treats a reused one as stolen,
// so requests that fail together wait for the same refresh instead of each sending their own.
let refreshInFlight: Promise<string> | null = null;

export function refreshAccessToken(refreshToken: string): Promise<string> {
  refreshInFlight ??= axios
    .post<{ accessToken: string; refreshToken: string }>('/api/auth/refresh', { refreshToken })
    .then(({ data }) => {
      // Signed out (or signed in again) while the refresh was out: that session is over, and
      // storing its tokens would bring it back half-way. The request fails instead.
      if (useAuthStore.getState().refreshToken !== refreshToken) throw new Error('The session ended during the refresh.');
      useAuthStore.getState().setTokens(data.accessToken, data.refreshToken);
      return data.accessToken;
    })
    .finally(() => {
      refreshInFlight = null;
    });
  return refreshInFlight;
}

// An expired access token is refreshed once and the request retried. A retried request that is
// refused again comes back here with _retry set. When nothing can help (no refresh token, the
// refresh refused, or a second 401), the user signs in again.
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
  }
);

export default apiClient;
