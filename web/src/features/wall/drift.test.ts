import { act, renderHook } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { driftAt, useDrift } from './drift';

// F-086 criterion 5: a slow drift of the layout protects screens from burn-in.

describe('burn-in drift', () => {
  it('moves a few pixels a minute and stays within 8 px of the middle', () => {
    for (let minute = 0; minute < 24 * 60; minute += 1) {
      const here = driftAt(minute);
      const next = driftAt(minute + 1);
      expect(Math.abs(here.x)).toBeLessThanOrEqual(8);
      expect(Math.abs(here.y)).toBeLessThanOrEqual(8);
      expect(Math.abs(next.x - here.x)).toBeLessThanOrEqual(3);
      expect(Math.abs(next.y - here.y)).toBeLessThanOrEqual(3);
    }
    expect(
      new Set(Array.from({ length: 60 }, (_, minute) => JSON.stringify(driftAt(minute)))).size,
    ).toBeGreaterThan(10);
  });

  describe('over time', () => {
    beforeEach(() => {
      vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    });
    afterEach(() => {
      vi.useRealTimers();
    });

    it('moves the layout once a minute', () => {
      const { result } = renderHook(() => useDrift());
      expect(result.current).toEqual(driftAt(0));

      act(() => {
        vi.advanceTimersByTime(59_999);
      });
      expect(result.current).toEqual(driftAt(0));
      act(() => {
        vi.advanceTimersByTime(1);
      });
      expect(result.current).toEqual(driftAt(1));
      act(() => {
        vi.advanceTimersByTime(5 * 60_000);
      });
      expect(result.current).toEqual(driftAt(6));
    });
  });
});
