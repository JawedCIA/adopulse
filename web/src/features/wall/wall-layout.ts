// The wall's layout rules (F-086), kept pure so they are tested without a browser's layout.

export type Orientation = 'landscape' | 'portrait';

/** Portrait when the screen is taller than wide; panels then restack in one column. */
export function orientationOf(width: number, height: number): Orientation {
  return height > width ? 'portrait' : 'landscape';
}

/**
 * The height the wall sizes itself by: the screen's height, but no more than a 16:9 screen of the same width has
 * (9:16 standing up). A screen taller than that, such as 16:10 or a browser in full screen, would otherwise get text
 * too wide for its width, and the bottom of the wall would be cut off.
 */
export function sizingHeight(width: number, height: number): number {
  const widest = orientationOf(width, height) === 'landscape' ? (width * 9) / 16 : (width * 16) / 9;
  return Math.min(height, widest);
}

/**
 * Text sizes in wall units (`--wu`, one hundredth of `sizingHeight`), so a 1080p TV read from 5 m away and a 720p
 * monitor show the same proportions: the headline at least 4 units and figures at least 3.
 */
export const wallType = {
  clock: 'calc(6*var(--wu))',
  headline: 'calc(4.5*var(--wu))',
  figure: 'calc(3.6*var(--wu))',
  label: 'calc(1.7*var(--wu))',
  small: 'calc(1.4*var(--wu))',
  ribbon: 'calc(3*var(--wu))',
} as const;

export type Headline = { tone: 'ok' | 'warning' | 'problem' | 'unknown'; text: string };

/** The headline: problems first, then the server's own status, then all is well. */
export function headline({
  problems,
  collected,
  platform,
}: {
  problems: number;
  collected: boolean;
  platform: 'up' | 'degraded' | 'down' | 'unknown';
}): Headline {
  if (problems > 0) {
    return {
      tone: 'problem',
      text: problems === 1 ? '1 problem needs attention' : `${String(problems)} problems need attention`,
    };
  }
  if (platform === 'down') {
    return { tone: 'problem', text: 'Server is down' };
  }
  if (platform === 'degraded') {
    return { tone: 'warning', text: 'Server is degraded' };
  }
  if (!collected) {
    return { tone: 'unknown', text: 'Waiting for data' };
  }
  return { tone: 'ok', text: 'All systems go' };
}
