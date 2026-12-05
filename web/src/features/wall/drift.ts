import { useEffect, useState } from 'react';

/**
 * Where the wall sits, in pixels from the middle, after `minute` minutes: two slow waves (24 and 37 minutes long), so
 * nothing stays on the same pixels for hours, moving at most a couple of pixels a minute.
 */
export function driftAt(minute: number): { x: number; y: number } {
  return {
    x: Math.round(8 * Math.sin((minute * 2 * Math.PI) / 24)),
    y: Math.round(6 * Math.sin((minute * 2 * Math.PI) / 37)),
  };
}

/** The drift for the wall, moving once a minute (F-086). */
export function useDrift(): { x: number; y: number } {
  const [minute, setMinute] = useState(0);
  useEffect(() => {
    const timer = window.setInterval(() => {
      setMinute((previous) => previous + 1);
    }, 60_000);
    return () => {
      window.clearInterval(timer);
    };
  }, []);
  return driftAt(minute);
}
