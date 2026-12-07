import { describe, it, expect, vi, afterEach } from 'vitest';
import axios from 'axios';
import { refreshAccessToken } from '../api/lottery';
import { useAuthStore } from '../stores/authStore';

afterEach(() => {
  vi.restoreAllMocks();
  useAuthStore.getState().logout();
});

describe('token refresh', () => {
  it('sends one refresh for requests that fail together, and stores the new tokens', async () => {
    let resolve!: (value: { data: { accessToken: string; refreshToken: string } }) => void;
    const post = vi.spyOn(axios, 'post').mockReturnValue(new Promise((r) => { resolve = r; }));

    const first = refreshAccessToken('old-refresh');
    const second = refreshAccessToken('old-refresh');
    resolve({ data: { accessToken: 'new-access', refreshToken: 'new-refresh' } });

    await expect(Promise.all([first, second])).resolves.toEqual(['new-access', 'new-access']);
    expect(post).toHaveBeenCalledTimes(1);
    expect(useAuthStore.getState()).toMatchObject({ accessToken: 'new-access', refreshToken: 'new-refresh' });
  });

  it('refreshes again after a refresh has finished', async () => {
    const post = vi.spyOn(axios, 'post')
      .mockResolvedValueOnce({ data: { accessToken: 'a1', refreshToken: 'r1' } })
      .mockRejectedValueOnce(new Error('revoked'));

    await expect(refreshAccessToken('r0')).resolves.toBe('a1');
    await expect(refreshAccessToken('r1')).rejects.toThrow('revoked');
    expect(post).toHaveBeenCalledTimes(2);
  });
});
