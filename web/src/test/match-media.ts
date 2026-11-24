// jsdom has no matchMedia. This fake models `(prefers-color-scheme: dark)`, which tests can flip, and
// `(max-width: Npx)` against a viewport width tests can set (the sidebar's small-screen rail, F-035).

type Listener = (event: MediaQueryListEvent) => void;

const DARK_QUERY = '(prefers-color-scheme: dark)';
let prefersDark = false;
let viewportWidth = 1280;
const listeners = new Set<Listener>();

export function installMatchMedia(initialPrefersDark = false): void {
  prefersDark = initialPrefersDark;
  viewportWidth = 1280;
  listeners.clear();
  window.matchMedia = (query: string): MediaQueryList => {
    const isDarkQuery = query === DARK_QUERY;
    const maxWidth = /^\(max-width: (\d+)px\)$/.exec(query)?.[1];
    return {
      media: query,
      get matches() {
        return maxWidth === undefined ? isDarkQuery && prefersDark : viewportWidth <= Number(maxWidth);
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

/** The viewport width that `(max-width: Npx)` queries are answered against. */
export function setViewportWidth(width: number): void {
  viewportWidth = width;
}
