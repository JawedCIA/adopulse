// The only module that touches browser storage (enforced by verify.sh). It holds UI
// preferences only, never tokens or anything sensitive (docs/SECURITY.md).

export type ThemePreference = 'system' | 'light' | 'dark';

/** Also read by public/theme-init.js before first paint; theme-init.test.ts keeps them in step. */
export const THEME_STORAGE_KEY = 'adopulse.theme';

export function readThemePreference(): ThemePreference {
  try {
    const stored = window.localStorage.getItem(THEME_STORAGE_KEY);
    return stored === 'light' || stored === 'dark' ? stored : 'system';
  } catch {
    // Storage can be disabled by browser policy; the OS setting still applies.
    return 'system';
  }
}

export function writeThemePreference(preference: ThemePreference): void {
  try {
    if (preference === 'system') {
      window.localStorage.removeItem(THEME_STORAGE_KEY);
    } else {
      window.localStorage.setItem(THEME_STORAGE_KEY, preference);
    }
  } catch {
    // Not persisting is acceptable: the choice still applies for this visit.
  }
}
