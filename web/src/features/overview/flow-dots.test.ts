import { readFileSync } from 'node:fs';

import { describe, expect, it } from 'vitest';

import { webPath } from '@/test/paths';

import { dotsFor, maxDots } from './flow-dots';

describe('flow dots', () => {
  it.each([
    [0, 0],
    [-1, 0],
    [1, 1],
    [2, 1],
    [3, 2],
    [9, 2],
    [10, 3],
    [29, 3],
    [30, 4],
    [5000, 4],
  ])('shows %d activity as %d dots', (activity, dots) => {
    expect(dotsFor(activity)).toBe(dots);
  });

  it('moves no dots when the viewer asks for reduced motion', () => {
    const css = readFileSync(webPath('src/app/theme.css'), 'utf8');
    const block =
      /\.app-flow-dot-4 \{[\s\S]*?@media \(prefers-reduced-motion: reduce\) \{([\s\S]*?)\n {2}\}/.exec(
        css,
      )?.[1] ?? '';

    expect(block).toMatch(/\.app-flow-dot \{\s*display: none;\s*\}/);
    expect(css).toMatch(/\.app-flow-dot \{\s*animation: app-flow 2\.4s linear infinite;/);
  });

  it('never shows more than the most dots', () => {
    expect(maxDots).toBe(4);
  });
});
