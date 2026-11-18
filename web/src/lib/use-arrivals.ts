import { useState } from 'react';

type Seen = { signature: string; known: Set<string>; arrived: Set<string> };

const none = new Set<string>();

/**
 * The keys that were not in the previous list (F-032: runs that just appeared or just started needing
 * attention), so the page can draw the eye to them once. Nothing is flagged on the first render, so
 * opening a page never lights up everything; a flag lasts until the list changes again.
 */
export function useArrivals(keys: string[]): Set<string> {
  const signature = keys.join('\n');
  const [seen, setSeen] = useState<Seen>(() => ({ signature, known: new Set(keys), arrived: none }));
  if (seen.signature === signature) {
    return seen.arrived;
  }
  // The list changed: remember it, with what is new since the last one (React's "adjust state while
  // rendering" pattern; it re-renders at once with the stored result).
  const arrived = new Set(keys.filter((key) => !seen.known.has(key)));
  setSeen({ signature, known: new Set(keys), arrived });
  return arrived;
}
