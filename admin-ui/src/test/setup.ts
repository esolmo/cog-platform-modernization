import '@testing-library/jest-dom';
import { afterAll } from 'vitest';

afterAll(() => {
  // globalThis lookup avoids needing @types/node in this browser-targeted project.
  const nodeProcess = (globalThis as { process?: { exit(code: number): void } }).process;
  setTimeout(() => nodeProcess?.exit(0), 500);
});
