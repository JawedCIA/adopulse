import { describe, expect, it } from 'vitest';

import { chipsFit, headline, orientationOf, tileSize, wallType } from './wall-layout';

// F-086 criteria 1 and 2: the layout choice, the text sizes, and the agent tile size.

describe('wall layout', () => {
  it.each<[number, number, 'landscape' | 'portrait']>([
    [1280, 720, 'landscape'],
    [1920, 1080, 'landscape'],
    [1080, 1920, 'portrait'],
    [768, 1024, 'portrait'],
  ])('lays out %ix%i as %s', (width, height, expected) => {
    expect(orientationOf(width, height)).toBe(expected);
  });

  it('sizes text by the screen height: the headline at least 4 vh and figures at least 3 vh', () => {
    const vh = (value: string) => Number(value.replace('vh', ''));

    expect(vh(wallType.headline)).toBeGreaterThanOrEqual(4);
    expect(vh(wallType.figure)).toBeGreaterThanOrEqual(3);
    expect(vh(wallType.clock)).toBeGreaterThanOrEqual(vh(wallType.headline));
  });
});

describe('agent tile size', () => {
  function fits(count: number, width: number, height: number) {
    const { size, gap, columns } = tileSize(count, width, height);
    const rows = Math.ceil(count / columns);
    return {
      size,
      used: { width: columns * size + (columns - 1) * gap, height: rows * size + (rows - 1) * gap },
    };
  }

  it.each([1, 12, 150, 800, 2000])('fits %i agents on a 1280x720 area', (count) => {
    const { size, used } = fits(count, 1280, 720);

    expect(size).toBeGreaterThanOrEqual(4);
    expect(used.width).toBeLessThanOrEqual(1280);
    expect(used.height).toBeLessThanOrEqual(720);
  });

  it('gives fewer agents bigger tiles, up to a limit', () => {
    expect(tileSize(10, 1280, 720).size).toBeGreaterThan(tileSize(2000, 1280, 720).size);
    expect(tileSize(1, 1280, 720).size).toBeLessThanOrEqual(64);
  });

  it('still gives a tile size for an area too small for every agent', () => {
    expect(tileSize(2000, 100, 100).size).toBe(4);
  });
});

describe('headline', () => {
  it('says all is well, names the problems, or waits for data', () => {
    expect(headline({ problems: 0, collected: true, platform: 'up' })).toEqual({
      tone: 'ok',
      text: 'All systems go',
    });
    expect(headline({ problems: 2, collected: true, platform: 'up' })).toEqual({
      tone: 'problem',
      text: '2 problems need attention',
    });
    expect(headline({ problems: 1, collected: true, platform: 'up' }).text).toBe('1 problem needs attention');
    expect(headline({ problems: 0, collected: true, platform: 'down' })).toEqual({
      tone: 'problem',
      text: 'Server is down',
    });
    expect(headline({ problems: 0, collected: true, platform: 'degraded' })).toEqual({
      tone: 'warning',
      text: 'Server is degraded',
    });
    expect(headline({ problems: 0, collected: false, platform: 'unknown' })).toEqual({
      tone: 'unknown',
      text: 'Waiting for data',
    });
  });
});

describe('named chips or tiles', () => {
  const names = (count: number) =>
    Array.from({ length: count }, (_, i) => `build-agent-${String(i).padStart(3, '0')}`);

  it('names every agent as a chip when they fit: 200 agents in 3 pools on a 1920x1080 wall', () => {
    expect(chipsFit({ names: names(200), pools: 3, width: 1100, height: 740, fontPx: 12 })).toBe(true);
  });

  it('falls back to tiles when they do not: 2,000 agents, or 200 on a small area', () => {
    expect(chipsFit({ names: names(2000), pools: 3, width: 1100, height: 740, fontPx: 12 })).toBe(false);
    expect(chipsFit({ names: names(200), pools: 3, width: 600, height: 300, fontPx: 12 })).toBe(false);
  });

  it('caps a long name, so a 120-character name counts as 20 characters', () => {
    const area = { pools: 3, width: 1100, height: 740, fontPx: 12 };
    const capped = chipsFit({ names: [...names(150), 'a'.repeat(20)], ...area });

    expect(capped).toBe(true);
    expect(chipsFit({ names: [...names(150), 'a'.repeat(120)], ...area })).toBe(capped);
  });

  it('fits no agents at all', () => {
    expect(chipsFit({ names: [], pools: 0, width: 100, height: 100, fontPx: 13 })).toBe(true);
  });
});
