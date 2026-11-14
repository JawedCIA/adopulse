import { readFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';

import { describe, expect, it } from 'vitest';

import { THEME_STORAGE_KEY, writeThemePreference } from '@/lib/preferences';
import { installMatchMedia } from '@/test/match-media';
import { webPath } from '@/test/paths';

// public/theme-init.js runs before first paint, outside the bundle, so it cannot import
// preferences.ts. These tests keep the two in step.
const script = readFileSync(webPath('public/theme-init.js'), 'utf8');
const indexHtml = readFileSync(webPath('index.html'), 'utf8');

function runThemeInit(): string | null {
  runInNewContext(script, { window, document });
  return document.documentElement.getAttribute('data-theme');
}

describe('theme-init.js', () => {
  it('uses the same storage key as preferences.ts', () => {
    expect(script).toContain(`'${THEME_STORAGE_KEY}'`);
  });

  it('is loaded as an external, render-blocking script before the app', () => {
    const themeInit = indexHtml.indexOf('<script src="/theme-init.js"></script>');
    const app = indexHtml.indexOf('<script type="module"');

    expect(themeInit).toBeGreaterThan(-1);
    expect(themeInit).toBeLessThan(app);
  });

  it('follows the OS when no preference is stored', () => {
    installMatchMedia(true);

    expect(runThemeInit()).toBe('dark');
  });

  it('applies a stored light preference over a dark OS', () => {
    installMatchMedia(true);
    writeThemePreference('light');

    expect(runThemeInit()).toBe('light');
  });

  it('applies a stored dark preference over a light OS', () => {
    writeThemePreference('dark');

    expect(runThemeInit()).toBe('dark');
  });
});
