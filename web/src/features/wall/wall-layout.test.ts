import { describe, expect, it } from 'vitest';

import { headline, orientationOf, sizingHeight, wallType } from './wall-layout';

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
    // In wall units, one hundredth of the screen height on a 16:9 screen.
    const vh = (value: string) => Number(/^calc\(([\d.]+)\*var\(--wu\)\)$/.exec(value)?.[1]);

    expect(vh(wallType.headline)).toBeGreaterThanOrEqual(4);
    expect(vh(wallType.figure)).toBeGreaterThanOrEqual(3);
    expect(vh(wallType.clock)).toBeGreaterThanOrEqual(vh(wallType.headline));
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

describe('the height the wall sizes itself by (F-097)', () => {
  it.each([
    [1920, 1080, 1080],
    [1280, 720, 720],
    [1920, 950, 950],
  ])('is the screen height on a 16:9 screen or a wider one: %i×%i', (width, height, expected) => {
    expect(sizingHeight(width, height)).toBe(expected);
  });

  it.each([
    [1920, 1200, 1080],
    [2560, 1600, 1440],
    [1280, 1024, 720],
  ])(
    'is capped at 16:9 on a taller screen, such as 16:10 in full screen: %i×%i',
    (width, height, expected) => {
      expect(sizingHeight(width, height)).toBe(expected);
    },
  );

  it('is capped at 9:16 on a standing screen', () => {
    expect(sizingHeight(1080, 1920)).toBe(1920);
    expect(sizingHeight(1080, 2400)).toBe(1920);
  });
});
