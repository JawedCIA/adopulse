import { readFileSync } from 'node:fs';

import { describe, expect, it } from 'vitest';

import { repoPath, webPath } from '@/test/paths';

// The web app ships copies of files from assets/brand (the source of truth).
// This keeps the copies identical, so a brand update cannot silently drift.
const copies: [string, string][] = [
  ['public/favicon.ico', 'favicon.ico'],
  ['public/brand/favicon.svg', 'svg/favicon.svg'],
  ['public/brand/apple-touch-icon.png', 'png/apple-touch-icon.png'],
  ['public/brand/adopulse-logo-light.svg', 'svg/adopulse-logo-light.svg'],
  ['public/brand/adopulse-logo-dark.svg', 'svg/adopulse-logo-dark.svg'],
  ['src/app/brand-tokens.css', 'brand-tokens.css'],
];

describe('brand assets', () => {
  it.each(copies)('%s is identical to assets/brand/%s', (copy, original) => {
    const copyBytes = readFileSync(webPath(copy));
    const originalBytes = readFileSync(repoPath('assets/brand', original));

    expect(copyBytes.equals(originalBytes)).toBe(true);
  });

  it('index.html links the bundled favicons and theme color from the brand head snippet', () => {
    const html = readFileSync(webPath('index.html'), 'utf8');

    expect(html).toMatch(/<link rel="icon" href="\/favicon.ico" sizes="48x48"\s*\/?>/);
    expect(html).toMatch(/<link rel="icon" href="\/brand\/favicon.svg" type="image\/svg\+xml"\s*\/?>/);
    expect(html).toMatch(/<link rel="apple-touch-icon" href="\/brand\/apple-touch-icon.png"\s*\/?>/);
    expect(html).toMatch(/<meta name="theme-color" content="#0A0540"\s*\/?>/);
  });
});
