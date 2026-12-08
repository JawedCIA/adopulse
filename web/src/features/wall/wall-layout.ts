// The wall's layout rules (F-086), kept pure so they are tested without a browser's layout.

export type Orientation = 'landscape' | 'portrait';

/** Portrait when the screen is taller than wide; panels then restack in one column. */
export function orientationOf(width: number, height: number): Orientation {
  return height > width ? 'portrait' : 'landscape';
}

/**
 * Text sizes relative to the screen's height, so a 1080p TV read from 5 m away and a 720p monitor show the same
 * proportions: the headline at least 4 vh and figures at least 3 vh.
 */
export const wallType = {
  clock: '6vh',
  headline: '4.5vh',
  figure: '3.6vh',
  label: '1.7vh',
  small: '1.4vh',
  ribbon: '3vh',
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
