import { readFileSync } from 'node:fs';

import { screen } from '@testing-library/react';
import axe from 'axe-core';
import { describe, expect, it } from 'vitest';

import { writeThemePreference, type ThemePreference } from '@/lib/preferences';
import { webPath } from '@/test/paths';
import { renderApp } from '@/test/render-app';

const paths = [
  '/',
  '/agents',
  '/queue',
  '/pipelines',
  '/failures',
  '/alerts',
  '/work-items',
  '/attachments',
  '/tests',
  '/pull-requests',
  '/trends',
  '/environments',
  '/usage',
  '/platform',
  '/access',
  '/settings',
  '/no-such-page',
];

async function seriousViolations(): Promise<string[]> {
  const results = await axe.run(document.body, {
    resultTypes: ['violations'],
    // jsdom does not lay out or paint, so contrast is checked in contrast.test.ts instead.
    rules: { 'color-contrast': { enabled: false } },
  });
  return results.violations
    .filter((violation) => violation.impact === 'serious' || violation.impact === 'critical')
    .map((violation) => `${violation.id}: ${violation.help} (${String(violation.nodes.length)} nodes)`);
}

describe.each<ThemePreference>(['light', 'dark'])('accessibility in the %s theme', (theme) => {
  it.each(paths)('%s has no serious or critical axe violations', async (path) => {
    writeThemePreference(theme);
    renderApp(path);
    await screen.findByRole('heading', { level: 1 });

    expect(document.documentElement).toHaveAttribute('data-theme', theme);
    expect(await seriousViolations()).toEqual([]);
  });
});

describe('keyboard use', () => {
  it('offers a skip link first that moves focus to the main content', async () => {
    const { user } = renderApp('/agents');

    await user.tab();
    const skipLink = screen.getByRole('link', { name: 'Skip to main content' });
    expect(skipLink).toHaveFocus();

    await user.keyboard('{Enter}');

    expect(screen.getByRole('main')).toHaveFocus();
  });

  it('reaches every sidebar link with Tab and opens it with Enter', async () => {
    const { user } = renderApp();
    const link = screen.getByRole('link', { name: 'Platform' });

    for (let presses = 0; presses < 30 && document.activeElement !== link; presses++) {
      await user.tab();
    }
    expect(link).toHaveFocus();

    await user.keyboard('{Enter}');

    expect(screen.getByRole('heading', { level: 1, name: 'Platform' })).toBeInTheDocument();
  });

  it('moves focus to the new page heading after navigation', async () => {
    const { user } = renderApp();

    await user.click(screen.getByRole('link', { name: 'Tests' }));

    expect(screen.getByRole('heading', { level: 1, name: 'Tests' })).toHaveFocus();
  });

  it('draws a visible focus ring with the ring token on every focusable element', () => {
    const css = readFileSync(webPath('src/app/theme.css'), 'utf8');

    expect(css).toMatch(/:focus-visible\s*\{[^}]*outline:\s*2px solid var\(--app-ring\)/);
    expect(css).not.toMatch(/outline:\s*(none|0)\b/);
  });
});
