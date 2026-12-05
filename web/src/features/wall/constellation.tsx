import { useLayoutEffect, useMemo, useRef, useState } from 'react';

import { durationSince } from '@/features/agents/format';
import {
  capacityState,
  capacityStates,
  type Capacity,
  type CapacityState,
} from '@/features/agents/capacity-options';
import type { PooledAgent } from '@/features/ops/api';
import { cn } from '@/lib/utils';

import { chipNameLimit, chipsFit, tileSize, wallType } from './wall-layout';

/**
 * Each state's color (the capacity donut's) and its own shape, so a state is never told by color alone: busy is a
 * filled square that pulses, idle an outlined square, offline a red diamond, disabled a short grey bar.
 */
const shapeStyle: Record<CapacityState, string> = {
  busy: 'bg-[var(--app-chart-1)] motion-safe:animate-pulse',
  idle: 'border-2 border-[var(--app-chart-2)]',
  offline: 'rotate-45 scale-75 bg-[var(--app-chart-3)]',
  disabled: 'scale-y-50 bg-[var(--app-chart-neutral)]',
};

const chipStyle: Record<CapacityState, string> = {
  busy: 'border-[var(--app-chart-1)] bg-[var(--app-chart-1)]/15',
  idle: 'border-[var(--app-chart-2)]/60',
  offline: 'border-[var(--app-chart-3)] bg-[var(--app-chart-3)]/20 font-semibold text-failure',
  disabled: 'border-glass-border text-muted-foreground',
};

const barStyle: Record<CapacityState, string> = {
  busy: 'bg-[var(--app-chart-1)]',
  idle: 'bg-[var(--app-chart-2)]',
  offline: 'bg-[var(--app-chart-3)]',
  disabled: 'bg-[var(--app-chart-neutral)]',
};

const states = ['busy', 'idle', 'offline', 'disabled'] as const;
const stateWords: Record<CapacityState, string> = {
  busy: 'busy',
  idle: 'idle',
  offline: 'offline',
  disabled: 'disabled',
};

/**
 * Every agent of the server, grouped by pool with its counts and a state bar (F-086). Agents are named chips where
 * they all fit; otherwise small tiles (fitting up to 2,000), with the offline and disabled agents named below.
 */
export function Constellation({
  agents,
  viewportHeight,
  chipSizes = [wallType.chip],
}: {
  agents: PooledAgent[];
  viewportHeight: number;
  /** Chip text sizes to try, largest first (vh); the focus scene (F-087) tries several before falling back to tiles. */
  chipSizes?: string[];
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

  const pools = useMemo(() => {
    const byPool = new Map<string, PooledAgent[]>();
    for (const agent of agents) {
      byPool.set(agent.poolName, [...(byPool.get(agent.poolName) ?? []), agent]);
    }
    return [...byPool.entries()]
      .sort(([a], [b]) => a.localeCompare(b))
      .map(([name, members]) => ({
        name,
        agents: [...members].sort((a, b) => a.name.localeCompare(b.name)),
        capacity: capacityStates(members),
      }));
  }, [agents]);

  const needsAction = useMemo(
    () =>
      agents
        .filter((agent) => {
          const state = capacityState(agent);
          return state === 'offline' || state === 'disabled';
        })
        .sort((a, b) => capacityState(b).localeCompare(capacityState(a)) || a.name.localeCompare(b.name)),
    [agents],
  );

  const size = `${String(agents.length)}:${String(box.width)}x${String(box.height)}`;
  // The estimate can be off for unusual names: if the chips overflow once drawn, the next smaller size is tried for
  // this size of area, and tiles after the last.
  const [overflowed, setOverflowed] = useState({ at: size, count: 0 });
  const skipped = overflowed.at === size ? overflowed.count : 0;
  const names = agents.map((agent) => agent.name);
  const fontPx =
    chipSizes
      .slice(skipped)
      .map((chipSize) => (viewportHeight * parseFloat(chipSize)) / 100)
      .find((px) => chipsFit({ names, pools: pools.length, ...box, fontPx: px })) ?? null;
  const chips = fontPx !== null;
  // Tiles: each pool's heading, counts, and bar take about 5.5 vh; the tiles share the rest. If they still overflow
  // once drawn (each pool ends on a part row), they shrink a pixel at a time until every agent shows.
  const [shrunk, setShrunk] = useState({ at: size, by: 0 });
  const shrinkBy = shrunk.at === size ? shrunk.by : 0;
  const tile = tileSize(
    agents.length,
    box.width,
    Math.max(40, box.height - pools.length * viewportHeight * 0.055),
  );
  const tilePx = Math.max(4, tile.size - shrinkBy);
  useLayoutEffect(() => {
    const element = area.current;
    if (element === null || element.scrollHeight <= element.clientHeight + 1) {
      return;
    }
    // Measured after drawing: only the drawn layout says whether the chips or tiles fit.
    if (chips) {
      const failedAt = chipSizes.findIndex(
        (chipSize) => (viewportHeight * parseFloat(chipSize)) / 100 === fontPx,
      );
      // eslint-disable-next-line react-hooks/set-state-in-effect
      setOverflowed({ at: size, count: failedAt + 1 });
    } else if (tilePx > 4) {
      setShrunk({ at: size, by: shrinkBy + 1 });
    }
  }, [chips, size, tilePx, shrinkBy, chipSizes, viewportHeight, fontPx]);

  return (
    <section aria-labelledby="wall-agents" className="flex h-full min-h-0 flex-col gap-[1vh]">
      <div className="flex items-baseline justify-between gap-4">
        <h2 id="wall-agents" className="font-semibold" style={{ fontSize: wallType.label }}>
          Agents
        </h2>
        <Legend />
      </div>
      <div
        ref={area}
        data-mode={chips ? 'chips' : 'tiles'}
        className="flex min-h-0 flex-1 flex-col gap-[1.2vh] overflow-hidden"
      >
        {pools.length === 0 ? (
          <p className="text-muted-foreground" style={{ fontSize: wallType.label }}>
            No agents collected yet.
          </p>
        ) : (
          pools.map((pool) => (
            <div key={pool.name} className="flex flex-col gap-[0.5vh]">
              <PoolHeading name={pool.name} capacity={pool.capacity} />
              {chips ? (
                <Chips agents={pool.agents} fontPx={fontPx} />
              ) : (
                <Tiles agents={pool.agents} size={tilePx} gap={tile.gap} />
              )}
            </div>
          ))
        )}
      </div>
      {needsAction.length > 0 && <NeedsAction agents={needsAction} visible={!chips} />}
    </section>
  );
}

function PoolHeading({ name, capacity }: { name: string; capacity: Capacity }) {
  return (
    <>
      <p className="flex items-baseline gap-3" style={{ fontSize: wallType.small }} aria-hidden="true">
        <span className="font-semibold">{name}</span>
        <span className="text-muted-foreground">
          {`${String(capacity.total)} · ${String(capacity.busy)} busy · ${String(capacity.idle)} idle`}
          {capacity.offline > 0 && (
            <span className="font-semibold text-failure">{` · ${String(capacity.offline)} offline`}</span>
          )}
          {capacity.disabled > 0 && ` · ${String(capacity.disabled)} disabled`}
        </span>
      </p>
      <p className="sr-only">
        {`${name}: ${String(capacity.total)} agents, ${String(capacity.busy)} busy, ${String(capacity.idle)} idle, ${String(capacity.offline)} offline, ${String(capacity.disabled)} disabled.`}
      </p>
      <div
        aria-hidden="true"
        data-testid="pool-bar"
        className="flex h-[0.6vh] overflow-hidden rounded-full bg-glass-border"
      >
        {states
          .filter((state) => capacity[state] > 0)
          .map((state) => (
            <span
              key={state}
              className={barStyle[state]}
              style={{ width: `${String((capacity[state] / capacity.total) * 100)}%` }}
            />
          ))}
      </div>
    </>
  );
}

function Chips({ agents, fontPx }: { agents: PooledAgent[]; fontPx: number }) {
  return (
    <ul aria-hidden="true" className="flex flex-wrap gap-1" style={{ fontSize: fontPx }}>
      {agents.map((agent) => {
        const state = capacityState(agent);
        return (
          <li
            key={`${String(agent.poolId)}-${String(agent.id)}`}
            data-state={state}
            title={`${agent.name}: ${stateWords[state]}`}
            className={cn(
              'flex h-[1.6em] items-center gap-[0.4em] rounded border px-[0.6em] leading-none',
              chipStyle[state],
            )}
          >
            <span className={cn('block size-[0.6em] shrink-0 rounded-[1px]', shapeStyle[state])} />
            <span className="truncate" style={{ maxWidth: `${String(chipNameLimit * 0.56)}em` }}>
              {agent.name}
            </span>
          </li>
        );
      })}
    </ul>
  );
}

function Tiles({ agents, size, gap }: { agents: PooledAgent[]; size: number; gap: number }) {
  return (
    <div aria-hidden="true" className="flex flex-wrap" style={{ gap }}>
      {agents.map((agent) => {
        const state = capacityState(agent);
        return (
          <span
            key={`${String(agent.poolId)}-${String(agent.id)}`}
            data-state={state}
            title={`${agent.name}: ${stateWords[state]}`}
            className={cn('block shrink-0 rounded-[2px]', shapeStyle[state])}
            style={{ width: size, height: size }}
          />
        );
      })}
    </div>
  );
}

const listLimit = 12;

/** The agents that need someone: offline first, then disabled, by name, with how long they have been so. */
function NeedsAction({ agents, visible }: { agents: PooledAgent[]; visible: boolean }) {
  const shown = agents.slice(0, listLimit);
  return (
    <div className={visible ? 'border-t border-glass-border pt-[1vh]' : 'sr-only'}>
      <h3 className="font-semibold text-failure" style={{ fontSize: wallType.small }}>
        {`Offline or disabled: ${String(agents.length)}`}
      </h3>
      <ul
        className="mt-[0.5vh] grid grid-cols-[repeat(auto-fill,minmax(22em,1fr))] gap-x-4 gap-y-1"
        style={{ fontSize: wallType.small }}
      >
        {shown.map((agent) => {
          const state = capacityState(agent);
          return (
            <li
              key={`${String(agent.poolId)}-${String(agent.id)}`}
              className="flex min-w-0 items-center gap-2"
            >
              <span
                aria-hidden="true"
                className={cn('block size-[0.7em] shrink-0 rounded-[1px]', shapeStyle[state])}
              />
              <span className={cn('shrink-0 font-medium', state === 'offline' && 'text-failure')}>
                {agent.name}
              </span>
              <span className="min-w-0 truncate text-muted-foreground">
                {`${stateWords[state]}${agent.statusChangedAt === null ? '' : ` ${durationSince(agent.statusChangedAt)}`} · ${agent.poolName}`}
              </span>
            </li>
          );
        })}
      </ul>
      {agents.length > listLimit && (
        <p className="mt-[0.5vh] text-muted-foreground" style={{ fontSize: wallType.small }}>
          {`and ${String(agents.length - listLimit)} more on the Agents page`}
        </p>
      )}
    </div>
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
            className={cn('block size-3 rounded-[2px]', shapeStyle[state], 'animate-none')}
          />
          {stateWords[state].charAt(0).toUpperCase() + stateWords[state].slice(1)}
        </li>
      ))}
    </ul>
  );
}
