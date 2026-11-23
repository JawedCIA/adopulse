/** The most dots one link of the flow shows. */
export const maxDots = 4;

/**
 * How many dots move along a link of the flow for an amount of activity: none when idle, then more as it grows
 * (1 for 1 or 2, 2 up to 9, 3 up to 29, 4 from 30). The speed stays the same, so the page stays calm.
 */
export function dotsFor(activity: number): number {
  if (activity <= 0) {
    return 0;
  }
  if (activity < 3) {
    return 1;
  }
  if (activity < 10) {
    return 2;
  }
  return activity < 30 ? 3 : maxDots;
}
