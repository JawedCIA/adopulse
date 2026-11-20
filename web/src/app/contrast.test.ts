import { describe, expect, it } from 'vitest';

import { themeTokens, type Tokens } from '@/test/token-css';

// jsdom cannot render, so axe's color-contrast rule cannot run there. This test computes
// WCAG 2.x contrast ratios straight from the theme tokens instead. Translucent colors (glass)
// are composited over the layers beneath them, ending on the opaque page background.

type Rgba = [number, number, number, number];

function resolve(tokens: Tokens, name: string, seen = new Set<string>()): string {
  const value = tokens.get(name);
  if (value === undefined) {
    throw new Error(`token ${name} is not defined`);
  }
  const reference = /^var\((--[\w-]+)\)$/.exec(value);
  if (reference?.[1] !== undefined) {
    if (seen.has(name)) {
      throw new Error(`token ${name} refers to itself`);
    }
    return resolve(tokens, reference[1], seen.add(name));
  }
  return value;
}

function parse(value: string, name: string): Rgba {
  const hex = /^#([0-9a-f]{2})([0-9a-f]{2})([0-9a-f]{2})$/i.exec(value);
  if (hex) {
    return [parseInt(hex[1] ?? '', 16), parseInt(hex[2] ?? '', 16), parseInt(hex[3] ?? '', 16), 1];
  }
  const rgba = /^rgba\(\s*(\d+),\s*(\d+),\s*(\d+),\s*([\d.]+)\s*\)$/i.exec(value);
  if (rgba) {
    return [Number(rgba[1]), Number(rgba[2]), Number(rgba[3]), Number(rgba[4])];
  }
  throw new Error(`token ${name} must be #rrggbb or rgba() for this check, got "${value}"`);
}

/** Composites the given layers (top first) over each other and finally over the page background. */
function flatten(tokens: Tokens, layers: string[]): Rgba {
  const stack = [...layers, '--ap-bg'].map((name) => parse(resolve(tokens, name), name));
  let [r, g, b] = stack[stack.length - 1] ?? [0, 0, 0, 1];
  for (const [lr, lg, lb, la] of stack.slice(0, -1).reverse()) {
    r = lr * la + r * (1 - la);
    g = lg * la + g * (1 - la);
    b = lb * la + b * (1 - la);
  }
  return [r, g, b, 1];
}

function luminance([r, g, b]: Rgba): number {
  const [lr = 0, lg = 0, lb = 0] = [r, g, b].map((channel) => {
    const c = channel / 255;
    return c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * lr + 0.7152 * lg + 0.0722 * lb;
}

function contrast(tokens: Tokens, foreground: string, background: string[]): number {
  const backdrop = flatten(tokens, background);
  const a = luminance(flatten(tokens, [foreground, ...background]));
  const b = luminance(backdrop);
  return (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);
}

const glass = ['--app-glass'];
const sidebar = ['--app-sidebar'];
const activeNav = ['--app-nav-active-bg', '--app-sidebar'];

const textPairs: [string, string[]][] = [
  ['--ap-fg', []],
  ['--ap-fg', ['--ap-surface']],
  ['--app-muted-fg', []],
  ['--app-muted-fg', ['--ap-surface']],
  ['--ap-accent', []],
  ['--ap-accent', ['--ap-surface']],
  ['--app-on-accent', ['--ap-accent']],
  ['--app-nav-active-fg', ['--app-nav-active-bg']],
  ['--ap-fg', glass],
  ['--app-muted-fg', glass],
  ['--ap-fg', sidebar],
  ['--app-muted-fg', sidebar],
  ['--app-nav-active-fg', activeNav],
  // F-045: the reason a file name does not fit its content, and its type chip, are failure-colored text.
  ['--app-failure', glass],
];

const uiPairs: [string, string[]][] = [
  ['--app-control-border', []],
  ['--app-control-border', ['--ap-surface']],
  ['--app-control-border', glass],
  ['--app-ring', []],
  ['--app-ring', ['--ap-surface']],
  ['--app-ring', glass],
  ['--ap-accent', activeNav],
  ['--app-success', glass],
  ['--app-indigo', glass],
  ['--app-warning', glass],
  ['--app-failure', glass],
  ['--app-success', ['--ap-surface']],
  ['--app-indigo', ['--ap-surface']],
  ['--app-warning', ['--ap-surface']],
  ['--app-failure', ['--ap-surface']],
  // F-040: work item state category colors (tile dots and chart bars).
  ...[
    '--app-cat-proposed',
    '--app-cat-inprogress',
    '--app-cat-resolved',
    '--app-cat-completed',
    '--app-chart-neutral',
  ].flatMap((token): [string, string[]][] => [
    [token, []],
    [token, ['--ap-surface']],
    [token, glass],
  ]),
];

const describeBackground = (layers: string[]) => (layers.length === 0 ? 'page' : layers.join(' over '));

describe.each<['light' | 'dark']>([['light'], ['dark']])('%s theme contrast', (theme) => {
  const tokens = themeTokens(theme);

  it.each(textPairs.map(([fg, bg]) => [fg, describeBackground(bg), bg] as const))(
    'text %s on %s meets 4.5:1',
    (foreground, _label, background) => {
      expect(contrast(tokens, foreground, [...background])).toBeGreaterThanOrEqual(4.5);
    },
  );

  it.each(uiPairs.map(([fg, bg]) => [fg, describeBackground(bg), bg] as const))(
    'UI %s on %s meets 3:1',
    (foreground, _label, background) => {
      expect(contrast(tokens, foreground, [...background])).toBeGreaterThanOrEqual(3);
    },
  );
});

describe('contrast checker', () => {
  it('computes the documented brand ratio for teal text on white', () => {
    const tokens: Tokens = new Map([
      ['--fg', '#0A6E5A'],
      ['--ap-bg', '#FFFFFF'],
    ]);

    expect(contrast(tokens, '--fg', [])).toBeCloseTo(6.2, 1);
  });

  it('flags bright teal on white as failing', () => {
    const tokens: Tokens = new Map([
      ['--fg', '#2EF5C8'],
      ['--ap-bg', '#FFFFFF'],
    ]);

    expect(contrast(tokens, '--fg', [])).toBeLessThan(3);
  });

  it('composites translucent layers over the page before measuring', () => {
    const tokens: Tokens = new Map([
      ['--fg', '#FFFFFF'],
      ['--glass', 'rgba(255, 255, 255, 0.5)'],
      ['--ap-bg', '#000000'],
    ]);

    // 50% white over black is mid grey, which white text on top barely contrasts with.
    expect(contrast(tokens, '--fg', ['--glass'])).toBeLessThan(4.5);
  });
});
