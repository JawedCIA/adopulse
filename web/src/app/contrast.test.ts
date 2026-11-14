import { readFileSync } from 'node:fs';

import { describe, expect, it } from 'vitest';

import { webPath } from '@/test/paths';

// jsdom cannot render, so axe's color-contrast rule cannot run there. This test computes
// WCAG 2.x contrast ratios straight from the theme tokens instead.

type Tokens = Map<string, string>;

const css = ['brand-tokens.css', 'tokens.css']
  .map((file) => readFileSync(webPath('src/app', file), 'utf8'))
  .join('\n');

function declarationsFor(selector: string): Tokens {
  const tokens: Tokens = new Map();
  const blocks = css.replace(/\/\*[\s\S]*?\*\//g, '').matchAll(/([^{}]+)\{([^{}]*)\}/g);
  for (const [, blockSelector = '', body = ''] of blocks) {
    if (blockSelector.trim().replaceAll("'", '"') !== selector) {
      continue;
    }
    for (const [, name = '', value = ''] of body.matchAll(/(--[\w-]+)\s*:\s*([^;]+);/g)) {
      tokens.set(name, value.trim());
    }
  }
  return tokens;
}

const light = declarationsFor(':root');
const dark = new Map([...light, ...declarationsFor(':root[data-theme="dark"]')]);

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
  if (!/^#[0-9a-f]{6}$/i.test(value)) {
    throw new Error(`token ${name} must be a #rrggbb color for this check, got "${value}"`);
  }
  return value;
}

function luminance(hex: string): number {
  const channels = [1, 3, 5].map((start) => parseInt(hex.slice(start, start + 2), 16) / 255);
  const [r = 0, g = 0, b = 0] = channels.map((c) =>
    c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4,
  );
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

function contrast(tokens: Tokens, foreground: string, background: string): number {
  const a = luminance(resolve(tokens, foreground));
  const b = luminance(resolve(tokens, background));
  return (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);
}

const textPairs: [string, string][] = [
  ['--ap-fg', '--ap-bg'],
  ['--ap-fg', '--ap-surface'],
  ['--app-muted-fg', '--ap-bg'],
  ['--app-muted-fg', '--ap-surface'],
  ['--ap-accent', '--ap-bg'],
  ['--ap-accent', '--ap-surface'],
  ['--app-on-accent', '--ap-accent'],
  ['--app-nav-active-fg', '--app-nav-active-bg'],
];

const uiPairs: [string, string][] = [
  ['--app-control-border', '--ap-bg'],
  ['--app-control-border', '--ap-surface'],
  ['--app-ring', '--ap-bg'],
  ['--app-ring', '--ap-surface'],
];

describe.each([
  ['light', light],
  ['dark', dark],
])('%s theme contrast', (_name, tokens) => {
  it.each(textPairs)('text %s on %s meets 4.5:1', (foreground, background) => {
    expect(contrast(tokens, foreground, background)).toBeGreaterThanOrEqual(4.5);
  });

  it.each(uiPairs)('UI %s on %s meets 3:1', (foreground, background) => {
    expect(contrast(tokens, foreground, background)).toBeGreaterThanOrEqual(3);
  });
});

describe('contrast checker', () => {
  it('computes the documented brand ratio for teal text on white', () => {
    const tokens: Tokens = new Map([
      ['--fg', '#0A6E5A'],
      ['--bg', '#FFFFFF'],
    ]);

    expect(contrast(tokens, '--fg', '--bg')).toBeCloseTo(6.2, 1);
  });

  it('flags bright teal on white as failing', () => {
    const tokens: Tokens = new Map([
      ['--fg', '#2EF5C8'],
      ['--bg', '#FFFFFF'],
    ]);

    expect(contrast(tokens, '--fg', '--bg')).toBeLessThan(3);
  });
});
