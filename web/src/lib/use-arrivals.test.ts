import { renderHook } from '@testing-library/react';
import { describe, expect, it } from 'vitest';

import { useArrivals } from './use-arrivals';

describe('useArrivals', () => {
  it('flags nothing on the first render', () => {
    const { result } = renderHook(({ keys }) => useArrivals(keys), { initialProps: { keys: ['a', 'b'] } });

    expect([...result.current]).toEqual([]);
  });

  it('flags keys that were not there before, until the next change', () => {
    const { result, rerender } = renderHook(({ keys }) => useArrivals(keys), {
      initialProps: { keys: ['a', 'b'] },
    });

    rerender({ keys: ['a', 'b', 'c'] });
    expect([...result.current]).toEqual(['c']);

    // The same list again (a refresh with no change) keeps the flag.
    rerender({ keys: ['a', 'b', 'c'] });
    expect([...result.current]).toEqual(['c']);

    rerender({ keys: ['b', 'c', 'd'] });
    expect([...result.current]).toEqual(['d']);
  });

  it('flags a key that comes back after it was gone', () => {
    const { result, rerender } = renderHook(({ keys }) => useArrivals(keys), {
      initialProps: { keys: ['a'] },
    });

    rerender({ keys: [] });
    rerender({ keys: ['a'] });

    expect([...result.current]).toEqual(['a']);
  });
});
