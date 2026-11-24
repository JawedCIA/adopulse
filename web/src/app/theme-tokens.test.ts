import { readFileSync } from 'node:fs';

import { describe, expect, it } from 'vitest';

import { webPath } from '@/test/paths';

import { tokensFor } from '@/test/token-css';

// F-005: the dark theme follows the design brief (Ref/), the accent stays brand teal.
const dark = tokensFor(':root[data-theme="dark"]');
const light = tokensFor(':root');

describe('dark theme palette', () => {
  it.each([
    ['--ap-bg', '#080824'],
    ['--app-sidebar-solid', '#101038'],
    ['--ap-surface', '#15153f'],
    ['--app-glass', 'rgba(35, 38, 95, 0.35)'],
    ['--app-indigo', '#6475ff'],
    ['--ap-fg', '#f5f7ff'],
    ['--app-muted-fg', '#a8b0d0'],
    ['--app-glass-border', 'rgba(130, 140, 255, 0.18)'],
    ['--ap-accent', 'var(--ap-teal)'],
  ])('%s is %s', (token, value) => {
    expect(dark.get(token)?.toLowerCase()).toBe(value);
  });

  it('keeps brand teal as the accent color', () => {
    expect(light.get('--ap-teal')).toBe('#2EF5C8');
  });
});

describe('theme token sets', () => {
  it('defines every dark token for the light theme too', () => {
    const missing = [...dark.keys()].filter((token) => !light.has(token));

    expect(missing).toEqual([]);
  });

  it.each(['--app-success', '--app-indigo', '--app-warning', '--app-failure'])(
    'defines the status color %s in both themes',
    (token) => {
      expect(light.get(token)).toBeDefined();
      expect(dark.get(token)).toBeDefined();
    },
  );
});

describe('motion', () => {
  const css = readFileSync(webPath('src/app/theme.css'), 'utf8');

  it('keeps transitions at 200 ms or less', () => {
    const durations = [...css.matchAll(/--app-duration[\w-]*:\s*(\d+)ms/g)].map((match) => Number(match[1]));

    expect(durations.length).toBeGreaterThan(0);
    expect(Math.max(...durations)).toBeLessThanOrEqual(200);
  });

  it('switches transitions and animations off under prefers-reduced-motion', () => {
    const reduced = /@media \(prefers-reduced-motion: reduce\)\s*\{([\s\S]*?)\n {2}\}/.exec(css)?.[1] ?? '';

    expect(reduced).toMatch(/transition-duration:\s*0\.01ms !important/);
    expect(reduced).toMatch(/animation-duration:\s*0\.01ms !important/);
  });
});

describe('dependencies', () => {
  it('adds no runtime dependency for the visual refinement', () => {
    const pkg = JSON.parse(readFileSync(webPath('package.json'), 'utf8')) as {
      dependencies: Record<string, string>;
    };

    expect(Object.keys(pkg.dependencies).sort()).toEqual(
      [
        '@fontsource-variable/inter',
        '@radix-ui/react-slot',
        'class-variance-authority',
        'clsx',
        'lucide-react',
        'react',
        'react-dom',
        'react-router',
        'tailwind-merge',
        // Added later by F-020 with approval (data fetching and API validation); F-005 itself added none.
        '@tanstack/react-query',
        'zod',
        // Added later by F-030 with approval (the agents table).
        '@tanstack/react-table',
        // Added later by F-031 with approval (the wait time chart).
        'echarts',
        // Added later by F-026 with approval (the live-updates client).
        '@microsoft/signalr',
      ].sort(),
    );
  });
});
