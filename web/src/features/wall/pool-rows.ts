import { capacityState, capacityStates, type Capacity } from '@/features/agents/capacity-options';
import type { PooledAgent } from '@/features/ops/api';

// The wall's agents as one row per pool (F-096), kept pure so the order and the fit are tested without a browser.

export type PoolRow = {
  name: string;
  capacity: Capacity;
  /** The pool's offline agents by name: the ones someone has to act on. */
  offline: string[];
};

/** Pools, most pressured first: most offline agents, then the highest share busy, then by name. */
export function poolRows(agents: PooledAgent[]): PoolRow[] {
  const byPool = new Map<string, PooledAgent[]>();
  for (const agent of agents) {
    byPool.set(agent.poolName, [...(byPool.get(agent.poolName) ?? []), agent]);
  }
  return [...byPool.entries()]
    .map(([name, members]) => ({
      name,
      capacity: capacityStates(members),
      offline: members
        .filter((agent) => capacityState(agent) === 'offline')
        .map((agent) => agent.name)
        .sort((a, b) => a.localeCompare(b)),
    }))
    .sort(
      (a, b) =>
        b.capacity.offline - a.capacity.offline ||
        busyShare(b.capacity) - busyShare(a.capacity) ||
        a.name.localeCompare(b.name),
    );
}

function busyShare(capacity: Capacity): number {
  return capacity.total === 0 ? 0 : capacity.busy / capacity.total;
}

/** Past this many pools the rows go into two columns. */
export const oneColumnLimit = 10;

export function columnsFor(pools: number): 1 | 2 {
  return pools > oneColumnLimit ? 2 : 1;
}

/** Heights in pixels: a pool's own row, its line of offline names, the gap between rows, and the closing note. */
export type RowSizes = { poolPx: number; offlinePx: number; gapPx: number; notePx: number };

export type PoolFit = {
  columns: PoolRow[][];
  /** Pools that did not fit, and their agents, for the "and N more" note; zero when every pool is drawn. */
  hidden: { pools: number; agents: number };
};

function rowHeight(row: PoolRow, sizes: RowSizes): number {
  return sizes.poolPx + (row.offline.length > 0 ? sizes.offlinePx : 0);
}

/**
 * Fills the columns in order, most pressured pool first, sharing the rows evenly between them. When not every pool fits, rows are taken off the end of the
 * last column until the note fits under them, so nothing is ever cut off without the note saying so.
 */
export function fitPools(rows: PoolRow[], height: number, columnCount: number, sizes: RowSizes): PoolFit {
  const columns: PoolRow[][] = Array.from({ length: Math.max(1, columnCount) }, () => []);
  const used = columns.map(() => 0);
  // Balanced: each column takes its share of the rows, and passes the rest on sooner when it runs out of height.
  const share = Math.ceil(rows.length / columns.length);
  let column = 0;
  let placed = 0;
  for (const row of rows) {
    let fitted = false;
    while (column < columns.length) {
      const needed = rowHeight(row, sizes) + (used[column] === 0 ? 0 : sizes.gapPx);
      const full = (columns[column]?.length ?? 0) >= share && column < columns.length - 1;
      if (!full && (used[column] ?? 0) + needed <= height) {
        columns[column]?.push(row);
        used[column] = (used[column] ?? 0) + needed;
        fitted = true;
        break;
      }
      column += 1;
    }
    if (!fitted) {
      break;
    }
    placed += 1;
  }

  if (placed < rows.length) {
    // The note goes under the last column that has room for it once rows are taken off its end.
    const last = columns.length - 1;
    const lastColumn = columns[last] ?? [];
    const noteNeeded = () => sizes.notePx + (lastColumn.length === 0 ? 0 : sizes.gapPx);
    while (lastColumn.length > 0 && (used[last] ?? 0) + noteNeeded() > height) {
      const removed = lastColumn.pop();
      if (removed !== undefined) {
        used[last] = lastColumn.reduce(
          (sum, row, index) => sum + rowHeight(row, sizes) + (index === 0 ? 0 : sizes.gapPx),
          0,
        );
        placed -= 1;
      }
    }
  }

  const drawn = new Set(columns.flat());
  const hiddenRows = rows.filter((row) => !drawn.has(row));
  return {
    columns: columns.filter((list, index) => list.length > 0 || index === 0),
    hidden: {
      pools: hiddenRows.length,
      agents: hiddenRows.reduce((sum, row) => sum + row.capacity.total, 0),
    },
  };
}

/** "and 3 more pools, 41 agents, on the Agents page". */
export function hiddenNote(hidden: PoolFit['hidden']): string {
  const pools = hidden.pools === 1 ? '1 more pool' : `${String(hidden.pools)} more pools`;
  const agents = hidden.agents === 1 ? '1 agent' : `${String(hidden.agents)} agents`;
  return `and ${pools}, ${agents}, on the Agents page`;
}

/**
 * The offline agents' names on one line of at most `maxChars` characters: as many names as fit, then "+N more".
 * A single name longer than the line is shown cut by the browser; the count still follows.
 */
export function offlineLine(names: string[], maxChars: number): string {
  const prefix = 'Offline: ';
  for (let shown = names.length; shown > 0; shown -= 1) {
    const rest = names.length - shown;
    const text = `${prefix}${names.slice(0, shown).join(', ')}${rest > 0 ? ` +${String(rest)} more` : ''}`;
    if (text.length <= maxChars || shown === 1) {
      return text;
    }
  }
  return `${prefix}${String(names.length)}`;
}

/**
 * Row heights for a screen `viewportHeight` pixels high; `scale` enlarges them for the agents scene (F-087). The rows
 * are drawn at exactly these heights, so the fit above is what the screen shows.
 */
export function rowSizes(viewportHeight: number, scale = 1): RowSizes & { fontPx: number } {
  const vh = viewportHeight / 100;
  const fontPx = 1.4 * scale * vh;
  return {
    fontPx,
    // One line per pool (the name, its bar, and its counts side by side) with a little room above and below.
    poolPx: Math.ceil(fontPx * 1.3 + 0.4 * scale * vh),
    offlinePx: Math.ceil(fontPx * 1.3),
    gapPx: Math.ceil(0.5 * scale * vh),
    notePx: Math.ceil(fontPx * 1.3),
  };
}

/** A pool's counts in words, as its row shows them: zeros of offline and disabled left out. */
export function countsText(capacity: Capacity): string {
  return [
    `${String(capacity.total)} · ${String(capacity.busy)} busy · ${String(capacity.idle)} idle`,
    capacity.offline > 0 ? ` · ${String(capacity.offline)} offline` : '',
    capacity.disabled > 0 ? ` · ${String(capacity.disabled)} disabled` : '',
  ].join('');
}

/**
 * The counts column's width in ems: the longest counts text of all pools, so the counts never wrap and every pool's
 * bar is the same length.
 */
export function countsEm(rows: PoolRow[]): number {
  const longest = Math.max(0, ...rows.map((row) => countsText(row.capacity).length));
  return Math.ceil(longest * 0.56 + 0.5);
}

/** A row's width in ems: a name of at least 8 em, a bar of at least 4 em, the counts, and the gaps between them. */
export function rowWidthEm(rows: PoolRow[]): number {
  return 8 + 4 + countsEm(rows) + 1.6;
}

/** The rows grow up to this many times their smallest size when there is room. */
export const maxGrowth = 2;

/**
 * The largest scale, from `base` up to `base × maxGrowth` in tenths, at which every pool fits the area in height and
 * every row fits its column in width; `base` when even that does not fit (the note then counts what is left out).
 */
export function growScale(
  rows: PoolRow[],
  area: { width: number; height: number },
  viewportHeight: number,
  base = 1,
): number {
  const columnCount = columnsFor(rows.length);
  for (let step = Math.round((maxGrowth - 1) * 10); step > 0; step -= 1) {
    const scale = base * (1 + step / 10);
    const sizes = rowSizes(viewportHeight, scale);
    const columnWidth = (area.width - sizes.fontPx * 2 * (columnCount - 1)) / columnCount;
    if (
      columnWidth >= sizes.fontPx * rowWidthEm(rows) &&
      fitPools(rows, area.height, columnCount, sizes).hidden.pools === 0
    ) {
      return scale;
    }
  }
  return base;
}
