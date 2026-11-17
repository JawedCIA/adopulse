import { describe, expect, it } from 'vitest';

import { formatWait } from './format';

describe('formatWait', () => {
  it.each([
    [0, '0 s'],
    [42.4, '42 s'],
    [59.6, '1 min'],
    [90, '1 min 30 s'],
    [599, '9 min 59 s'],
    [600, '10 min'],
    [3599, '60 min'],
    [3600, '1 h'],
    [3600 + 25 * 60, '1 h 25 min'],
    [2 * 3600 - 20, '2 h'],
    [50 * 3600, '50 h'],
  ])('shows %f seconds as %s', (seconds, text) => {
    expect(formatWait(seconds)).toBe(text);
  });
});
