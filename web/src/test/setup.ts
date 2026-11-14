import '@testing-library/jest-dom/vitest';

import { cleanup } from '@testing-library/react';
import { afterEach, beforeEach } from 'vitest';

import { writeThemePreference } from '@/lib/preferences';

import { installMatchMedia } from './match-media';

// Tests under scripts/ run in the node environment, which has no DOM to reset.
const hasDom = typeof window !== 'undefined';

beforeEach(() => {
  if (!hasDom) {
    return;
  }
  installMatchMedia();
  writeThemePreference('system');
  document.documentElement.removeAttribute('data-theme');
});

afterEach(() => {
  if (hasDom) {
    cleanup();
  }
});
