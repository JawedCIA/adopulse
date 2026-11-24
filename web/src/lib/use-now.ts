import { useEffect, useState } from 'react';

/**
 * The current time, re-read on each boundary of `everyMs` (each whole second, each whole minute), so a "12 s ago"
 * or a clock moves without refetching anything (F-034). Aligning to the boundary keeps a minute clock from lagging
 * up to a minute behind the real one.
 */
export function useNow(everyMs: number): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    let timer: ReturnType<typeof setTimeout>;
    const schedule = () => {
      timer = setTimeout(
        () => {
          setNow(Date.now());
          schedule();
        },
        everyMs - (Date.now() % everyMs),
      );
    };
    schedule();
    return () => {
      clearTimeout(timer);
    };
  }, [everyMs]);
  return now;
}
