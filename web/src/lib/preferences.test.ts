import { describe, expect, it, vi } from 'vitest';

import { readThemePreference, THEME_STORAGE_KEY, writeThemePreference } from './preferences';

describe('theme preference', () => {
  it('defaults to system when nothing is stored', () => {
    expect(readThemePreference()).toBe('system');
  });

  it('round-trips light and dark', () => {
    writeThemePreference('dark');
    expect(readThemePreference()).toBe('dark');

    writeThemePreference('light');
    expect(readThemePreference()).toBe('light');
  });

  it('removes the stored value when set back to system', () => {
    const removeItem = vi.spyOn(Storage.prototype, 'removeItem');
    writeThemePreference('dark');

    writeThemePreference('system');

    expect(removeItem).toHaveBeenCalledWith(THEME_STORAGE_KEY);
    expect(readThemePreference()).toBe('system');
  });

  it('ignores an unknown stored value', () => {
    vi.spyOn(Storage.prototype, 'getItem').mockReturnValue('neon');

    expect(readThemePreference()).toBe('system');
  });

  it('falls back to system when storage is unavailable', () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('blocked');
    });

    expect(readThemePreference()).toBe('system');
  });

  it('does not throw when storage rejects a write', () => {
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('quota');
    });

    expect(() => {
      writeThemePreference('dark');
    }).not.toThrow();
  });
});
