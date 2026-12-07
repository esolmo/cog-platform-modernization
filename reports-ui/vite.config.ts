import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5177,
    watch: {
      usePolling: true,
      interval: 1000,
    },
    proxy: {
      // Sign-in goes to auth-service; every other API call to reports-service.
      '/api/auth': {
        target: 'http://localhost:5010',
        changeOrigin: true,
      },
      '/api': {
        target: 'http://localhost:5070',
        changeOrigin: true,
      },
    },
  },
  test: {
    globals: true,
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    pool: 'forks',
    exclude: ['**/node_modules/**', '**/e2e/**'],
    coverage: {
      provider: 'v8',
      reporter: ['text', 'lcov'],
      include: ['src/**'],
      // main.tsx only mounts <App /> into the page.
      exclude: ['src/test/**', 'src/main.tsx', 'src/**/*.d.ts'],
      // CI fails below these (npm run test:coverage).
      thresholds: { lines: 90, statements: 90, functions: 90, branches: 90 },
    },
  },
});
