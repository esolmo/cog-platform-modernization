'use strict'

import { defineConfig } from 'vitest/config'

export default defineConfig({
  test: {
    globals: true,
    environment: 'happy-dom',
    setupFiles: ['./tests/setup.ts'],
    pool: 'forks',
    coverage: {
      provider: 'v8',
      reporter: ['text', 'lcov'],
      include: ['src/**'],
      // CI fails below these (npm run test:coverage).
      thresholds: { lines: 90, statements: 90, functions: 90, branches: 90 },
    },
  },
})
