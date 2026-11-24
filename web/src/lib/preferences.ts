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

/** The connection the header selector last used (an id, not a secret). */
export const CONNECTION_STORAGE_KEY = 'adopulse.connection';

export function readConnectionPreference(): string | null {
  try {
    return window.localStorage.getItem(CONNECTION_STORAGE_KEY);
  } catch {
    return null;
  }
}

export function writeConnectionPreference(connectionId: string | null): void {
  try {
    if (connectionId === null) {
      window.localStorage.removeItem(CONNECTION_STORAGE_KEY);
    } else {
      window.localStorage.setItem(CONNECTION_STORAGE_KEY, connectionId);
    }
  } catch {
    // Not persisting is acceptable: the choice still applies for this visit.
  }
}

/** Whether the sidebar is collapsed to its icon rail (F-035); null when the viewer has not chosen. */
export const SIDEBAR_STORAGE_KEY = 'adopulse.sidebar';

export function readSidebarCollapsed(): boolean | null {
  try {
    const stored = window.localStorage.getItem(SIDEBAR_STORAGE_KEY);
    return stored === 'rail' ? true : stored === 'expanded' ? false : null;
  } catch {
    return null;
  }
}

export function writeSidebarCollapsed(collapsed: boolean): void {
  try {
    window.localStorage.setItem(SIDEBAR_STORAGE_KEY, collapsed ? 'rail' : 'expanded');
  } catch {
    // Not persisting is acceptable: the choice still applies for this visit.
  }
}

/** Forgets the sidebar choice, so the default for the screen applies again. */
export function clearSidebarCollapsed(): void {
  try {
    window.localStorage.removeItem(SIDEBAR_STORAGE_KEY);
  } catch {
    // Nothing stored, or storage disabled: the default applies either way.
  }
}
