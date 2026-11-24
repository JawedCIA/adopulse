import '@testing-library/jest-dom/vitest';

import { cleanup } from '@testing-library/react';
import { afterAll, afterEach, beforeAll, beforeEach, vi } from 'vitest';

import { writeConnectionPreference, writeThemePreference } from '@/lib/preferences';

import { fakeConnections } from './fake-signalr';
import { installMatchMedia } from './match-media';

// No test opens a real hub connection (F-026): the SignalR client is a fake that tests can drive.
vi.mock('@microsoft/signalr', () => import('./fake-signalr'));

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
  fakeConnections.length = 0;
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
