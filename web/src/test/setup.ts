import '@testing-library/jest-dom/vitest';

import { cleanup } from '@testing-library/react';
import { afterAll, afterEach, beforeAll, beforeEach } from 'vitest';

import { writeConnectionPreference, writeThemePreference } from '@/lib/preferences';

import { installMatchMedia } from './match-media';

// Tests under scripts/ run in the node environment, which has no DOM to reset.
const hasDom = typeof window !== 'undefined';

// MSW is loaded only for DOM tests; it fakes the dashboard API and fails on unexpected requests.
const msw = hasDom ? await import('./msw') : undefined;

beforeAll(() => {
  msw?.server.listen({ onUnhandledFrame: 'error' });
});

beforeEach(() => {
  if (!hasDom) {
    return;
  }
  installMatchMedia();
  writeThemePreference('system');
  writeConnectionPreference(null);
  document.documentElement.removeAttribute('data-theme');
});

afterEach(() => {
  if (hasDom) {
    cleanup();
    msw?.server.resetHandlers();
  }
});

afterAll(() => {
  msw?.server.close();
});
