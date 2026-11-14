import { screen } from '@testing-library/react';
import { act } from 'react';
import { describe, expect, it } from 'vitest';

import { readThemePreference, writeThemePreference } from '@/lib/preferences';
import { installMatchMedia, setOsPrefersDark } from '@/test/match-media';
import { renderApp } from '@/test/render-app';

function theme(): string | null {
  return document.documentElement.getAttribute('data-theme');
}

describe('theme toggle', () => {
  it('starts on System and follows the OS setting', () => {
    installMatchMedia(true);

    renderApp();

    expect(screen.getByRole('radio', { name: 'System' })).toBeChecked();
    expect(theme()).toBe('dark');
  });

  it('tracks OS changes while on System', () => {
    renderApp();
    expect(theme()).toBe('light');

    act(() => {
      setOsPrefersDark(true);
    });

    expect(theme()).toBe('dark');
  });

  it('switches to Dark and persists the choice', async () => {
    const { user } = renderApp();

    await user.click(screen.getByRole('radio', { name: 'Dark' }));

    expect(theme()).toBe('dark');
    expect(readThemePreference()).toBe('dark');
  });

  it('keeps an explicit Light choice when the OS turns dark', async () => {
    const { user } = renderApp();
    await user.click(screen.getByRole('radio', { name: 'Light' }));

    act(() => {
      setOsPrefersDark(true);
    });

    expect(theme()).toBe('light');
  });

  it('restores the stored preference on the next visit', () => {
    writeThemePreference('dark');

    renderApp();

    expect(screen.getByRole('radio', { name: 'Dark' })).toBeChecked();
    expect(theme()).toBe('dark');
  });

  it('can be operated with the keyboard', async () => {
    const { user } = renderApp();
    screen.getByRole('radio', { name: 'System' }).focus();

    await user.keyboard('{ArrowRight}');

    expect(screen.getByRole('radio', { name: 'Light' })).toBeChecked();
  });
});
