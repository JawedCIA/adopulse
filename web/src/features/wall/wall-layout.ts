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
  chip: '1.1vh',
  ribbon: '3vh',
} as const;

const minTile = 4;
const maxTile = 64;

/**
 * The largest square tile (4 to 64 px) and its gap that lays out <paramref name="count"/> agents in a grid within the
 * area; at 4 px the grid may overflow an area too small for every agent.
 */
export function tileSize(
  count: number,
  width: number,
  height: number,
): { size: number; gap: number; columns: number } {
  const agents = Math.max(1, count);
  for (let size = maxTile; size > minTile; size -= 1) {
    const gap = gapFor(size);
    const columns = Math.max(1, Math.floor((width + gap) / (size + gap)));
    const rows = Math.ceil(agents / columns);
    if (rows * size + (rows - 1) * gap <= height) {
      return { size, gap, columns };
    }
  }
  const gap = gapFor(minTile);
  return { size: minTile, gap, columns: Math.max(1, Math.floor((width + gap) / (minTile + gap))) };
}

function gapFor(size: number): number {
  return size >= 16 ? 4 : size >= 8 ? 2 : 1;
}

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

/** The longest name a chip shows before it ends in "…". */
export const chipNameLimit = 20;

/**
 * Whether every agent fits as a named chip (the name in text `fontPx` high) in the area, with a heading line per
 * pool; otherwise the wall falls back to tiles and names only the offline and disabled agents.
 */
export function chipsFit({
  names,
  pools,
  width,
  height,
  fontPx,
}: {
  names: string[];
  pools: number;
  width: number;
  height: number;
  fontPx: number;
}): boolean {
  if (names.length === 0) {
    return true;
  }
  const longest = Math.min(chipNameLimit, Math.max(...names.map((name) => name.length)));
  const gap = 4;
  // A chip is the name (about 0.56 em a character) with 0.6 em padding each side, 1.6 em high.
  const chipWidth = longest * fontPx * 0.56 + fontPx * 1.2;
  const chipHeight = fontPx * 1.6;
  const columns = Math.max(1, Math.floor((width + gap) / (chipWidth + gap)));
  // Each pool starts a new row and has a heading line and a bar.
  const rows = Math.ceil(names.length / columns) + pools;
  const used = rows * (chipHeight + gap) + pools * fontPx * 3;
  return used <= height;
}
