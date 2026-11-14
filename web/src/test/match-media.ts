// jsdom has no matchMedia. This fake models only `(prefers-color-scheme: dark)`,
// which is the one query the app uses, and lets tests flip the OS setting.

type Listener = (event: MediaQueryListEvent) => void;

const DARK_QUERY = '(prefers-color-scheme: dark)';
let prefersDark = false;
const listeners = new Set<Listener>();

export function installMatchMedia(initialPrefersDark = false): void {
  prefersDark = initialPrefersDark;
  listeners.clear();
  window.matchMedia = (query: string): MediaQueryList => {
    const isDarkQuery = query === DARK_QUERY;
    return {
      media: query,
      get matches() {
        return isDarkQuery && prefersDark;
      },
      onchange: null,
      addEventListener: (_type: string, listener: Listener) => {
        if (isDarkQuery) {
          listeners.add(listener);
        }
      },
      removeEventListener: (_type: string, listener: Listener) => {
        listeners.delete(listener);
      },
      addListener: () => undefined,
      removeListener: () => undefined,
      dispatchEvent: () => false,
    } as unknown as MediaQueryList;
  };
}

export function setOsPrefersDark(value: boolean): void {
  prefersDark = value;
  for (const listener of listeners) {
    listener({ matches: value, media: DARK_QUERY } as MediaQueryListEvent);
  }
}
