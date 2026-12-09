import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5174,
    watch: {
      usePolling: true,
      interval: 1000,
    },
    proxy: {
      '/api/auth': {
        target: 'http://localhost:5010',
        changeOrigin: true,
      },
      // Agent reports from wagers: betting-service's /api, under its own prefix.
      '/betting-api': {
        target: 'http://localhost:5050',
        changeOrigin: true,
        rewrite: (path) => path.replace(/^\/betting-api/, '/api'),
      },
      '/api': {
        target: 'http://localhost:5020',
        changeOrigin: true,
      },
    },
  },
  test: {
    globals: true,
    environment: 'jsdom',
    setupFiles: './src/test/setup.ts',
    pool: 'forks',
    exclude: ['**/node_modules/**', '**/e2e/**'],
    coverage: {
      provider: 'v8',
      reporter: ['text', 'lcov'],
      include: ['src/**'],
      exclude: ['src/test/**', 'src/main.tsx', 'src/types/**', 'src/**/*.d.ts'],
      // CI fails below these: every page, edge cases included, is under test.
      thresholds: { lines: 90, statements: 90, functions: 90, branches: 90 },
    },
  },
});
