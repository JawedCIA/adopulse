import { Monitor } from 'lucide-react';
import { useLayoutEffect, useMemo, useRef, useState } from 'react';

import type { Capacity, CapacityState } from '@/features/agents/capacity-options';
import { osLine } from '@/features/agents/os';
import type { PooledAgent } from '@/features/ops/api';
import { cn } from '@/lib/utils';

import {
  columnsFor,
  countsEm,
  countsText,
  fitPools,
  growScale,
  hiddenNote,
  offlineLine,
  poolRows,
  rowSizes,
  type PoolRow,
} from './pool-rows';
import { wallType } from './wall-layout';

const barStyle: Record<CapacityState, string> = {
  busy: 'bg-[var(--app-chart-1)] motion-safe:animate-pulse',
  idle: 'bg-[var(--app-chart-2)]',
  offline: 'bg-[var(--app-chart-3)]',
  disabled: 'bg-[var(--app-chart-neutral)]',
};

const states = ['busy', 'idle', 'offline', 'disabled'] as const;

/** Roughly how wide a character of the row text is, in ems, to fit the offline names on one line. */
const charEm = 0.56;

/**
 * Every pool of the server on one row each (F-096): its bar of busy, idle, offline, and disabled agents, the counts in
 * words, and its offline agents by name. The most pressured pools come first; past 10 pools the rows share two
 * columns, and pools that still do not fit are counted in a closing note, never cut off silently.
 */
export function AgentPools({
  agents,
  viewportHeight,
  scale = 1,
}: {
  agents: PooledAgent[];
  viewportHeight: number;
  /** Larger rows for the agents scene (F-087). */
  scale?: number;
}) {
  const area = useRef<HTMLDivElement>(null);
  const [box, setBox] = useState({ width: 960, height: 520 });
  useLayoutEffect(() => {
    const element = area.current;
    if (element === null || typeof ResizeObserver === 'undefined') {
      return;
    }
    const observer = new ResizeObserver(([entry]) => {
      if (entry !== undefined && entry.contentRect.width > 0) {
        setBox({ width: entry.contentRect.width, height: entry.contentRect.height });
      }
    });
    observer.observe(element);
    return () => {
      observer.disconnect();
    };
  }, []);

  const rows = useMemo(() => poolRows(agents), [agents]);
  // Few pools get large rows; many get the smallest size at which they still fit (F-096).
  const grown = growScale(rows, box, viewportHeight, scale);
  const sizes = rowSizes(viewportHeight, grown);
  const columnCount = columnsFor(rows.length);
  const fit = fitPools(rows, box.height, columnCount, sizes);
  const columnGap = sizes.fontPx * 2;
  const columnWidth = (box.width - columnGap * (columnCount - 1)) / columnCount;
  const maxChars = Math.max(10, Math.floor(columnWidth / (sizes.fontPx * charEm)));
  const countsWidth = countsEm(rows);

  return (
    <section aria-labelledby="wall-agents" className="flex h-full min-h-0 flex-col gap-[calc(1*var(--wu))]">
      {/* Room on the right for the panel's alert icon, so it never covers the legend. */}
      <div className="flex items-baseline justify-between gap-4 pr-[calc(4*var(--wu))]">
        <h2 id="wall-agents" className="font-semibold" style={{ fontSize: wallType.label }}>
          Agents
        </h2>
        <Legend />
      </div>
      <div ref={area} className="min-h-0 flex-1 overflow-hidden">
        {rows.length === 0 ? (
          <p className="text-muted-foreground" style={{ fontSize: wallType.label }}>
            No agents collected yet.
          </p>
        ) : (
          <div
            data-columns={columnCount}
            className="grid h-full items-start"
            style={{ gridTemplateColumns: `repeat(${String(columnCount)}, minmax(0, 1fr))`, columnGap }}
          >
            {Array.from({ length: columnCount }, (_, index) => {
              const column = fit.columns[index] ?? [];
              const last = index === columnCount - 1;
              return (
                <ul key={index} className="flex min-w-0 flex-col" style={{ gap: sizes.gapPx }}>
                  {column.map((row) => (
                    <PoolLine
                      key={row.name}
                      row={row}
                      sizes={sizes}
                      maxChars={maxChars}
                      countsWidth={countsWidth}
                    />
                  ))}
                  {last && fit.hidden.pools > 0 && (
                    <li
                      className="text-muted-foreground"
                      style={{ fontSize: sizes.fontPx, lineHeight: 1.3, height: sizes.notePx }}
                    >
                      {hiddenNote(fit.hidden)}
                    </li>
                  )}
                </ul>
              );
            })}
          </div>
        )}
      </div>
      {/* Below the rows' measured area, which shrinks to make room: the rows' fit counts this line (F-098). */}
      {rows.length > 0 && (
        <p
          data-testid="os-line"
          className="flex shrink-0 items-center gap-[0.5em] truncate text-muted-foreground"
          style={{ fontSize: wallType.label }}
        >
          <Monitor aria-hidden="true" className="size-[1em] shrink-0" />
          <span className="sr-only">Operating systems: </span>
          <span className="truncate">{osLine(agents)}</span>
        </p>
      )}
    </section>
  );
}

function PoolLine({
  row,
  sizes,
  maxChars,
  countsWidth,
}: {
  row: PoolRow;
  sizes: ReturnType<typeof rowSizes>;
  maxChars: number;
  /** The counts column's width in ems, the same for every pool. */
  countsWidth: number;
}) {
  const { name, capacity, offline } = row;
  const height = sizes.poolPx + (offline.length > 0 ? sizes.offlinePx : 0);
  return (
    <li
      data-pool={name}
      className="flex min-w-0 flex-col justify-center"
      style={{ height, fontSize: sizes.fontPx, lineHeight: 1.3 }}
    >
      <div aria-hidden="true" className="flex min-w-0 items-center gap-[0.8em]">
        {/* A third of the row, giving way (down to 8 em, as rowWidthEm counts it) before the counts would be cut off. */}
        <span className="min-w-[8em] flex-[0_1_32%] truncate font-semibold">{name}</span>
        <Bar capacity={capacity} />
        <Counts capacity={capacity} width={countsWidth} />
      </div>
      {offline.length > 0 && (
        <p aria-hidden="true" data-testid="offline-names" className="truncate font-semibold text-failure">
          {offlineLine(offline, maxChars)}
        </p>
      )}
      <p className="sr-only">
        {`${name}: ${String(capacity.total)} agents, ${String(capacity.busy)} busy, ${String(capacity.idle)} idle, ${String(capacity.offline)} offline, ${String(capacity.disabled)} disabled.`}
        {offline.length > 0 && ` Offline: ${offline.join(', ')}.`}
      </p>
    </li>
  );
}

function Bar({ capacity }: { capacity: Capacity }) {
  return (
    <div
      data-testid="pool-bar"
      className="flex h-[0.7em] min-w-[3em] flex-1 overflow-hidden rounded-full bg-glass-border"
    >
      {states
        .filter((state) => capacity[state] > 0)
        .map((state) => (
          <span
            key={state}
            data-state={state}
            className={barStyle[state]}
            style={{ width: `${String((capacity[state] / capacity.total) * 100)}%` }}
          />
        ))}
    </div>
  );
}

/**
 * The counts in words, so a state is never told by colour alone; offline in red, and zeros of the rare states left out.
 * A fixed width keeps every pool's bar the same length, so the bars compare at a glance.
 */
function Counts({ capacity, width }: { capacity: Capacity; width: number }) {
  const text = countsText(capacity);
  const offline = ` · ${String(capacity.offline)} offline`;
  const at = capacity.offline > 0 ? text.indexOf(offline) : -1;
  return (
    <span
      className="shrink-0 whitespace-nowrap text-right tabular-nums text-muted-foreground"
      style={{ width: `${String(width)}em` }}
    >
      {at === -1 ? (
        text
      ) : (
        <>
          {text.slice(0, at)}
          <span className="font-semibold text-failure">{offline}</span>
          {text.slice(at + offline.length)}
        </>
      )}
    </span>
  );
}

function Legend() {
  return (
    <ul
      className="flex flex-wrap items-center gap-4 text-muted-foreground"
      style={{ fontSize: wallType.small }}
    >
      {states.map((state) => (
        <li key={state} className="flex items-center gap-1.5">
          <span
            aria-hidden="true"
            className={cn('block h-2 w-4 rounded-full', barStyle[state], 'animate-none')}
          />
          {state.charAt(0).toUpperCase() + state.slice(1)}
        </li>
      ))}
    </ul>
  );
}
