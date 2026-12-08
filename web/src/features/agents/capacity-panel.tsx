import { CircleCheck, TriangleAlert } from 'lucide-react';
import { useMemo } from 'react';

import { GlassCard } from '@/components/ui/glass-card';
import type { CollectionFreshness, PooledAgent } from '@/features/ops/api';
import { themeColor } from '@/lib/charts';
import { Chart, useThemeValues } from '@/lib/charts/chart';

import {
  capacityOptions,
  capacityOrder,
  capacityStates,
  type CapacityColors,
  type CapacityState,
} from './capacity-options';
import { osLine } from './os';

function readColors(): CapacityColors {
  return {
    busy: themeColor('--app-chart-1', '#00876a'),
    idle: themeColor('--app-chart-2', '#4c58d9'),
    offline: themeColor('--app-chart-3', '#c2352b'),
    disabled: themeColor('--app-chart-neutral', '#858399'),
    surface: themeColor('--ap-surface', '#ffffff'),
  };
}

const swatch: Record<(typeof capacityOrder)[number]['key'], string> = {
  busy: 'bg-[var(--app-chart-1)]',
  idle: 'bg-[var(--app-chart-2)]',
  offline: 'bg-[var(--app-chart-3)]',
  disabled: 'bg-[var(--app-chart-neutral)]',
};

/** Live when every collector behind the data is ok; stale when any is late or failing. */
function LiveBadge({ freshness }: { freshness: CollectionFreshness[] }) {
  if (freshness.some((entry) => entry.collectorState === 'late' || entry.collectorState === 'failing')) {
    return (
      <span className="inline-flex items-center gap-1 rounded-full border border-warning/50 px-2 py-0.5 text-xs text-warning">
        <TriangleAlert aria-hidden="true" className="size-3.5" />
        Stale
      </span>
    );
  }
  if (freshness.length > 0 && freshness.every((entry) => entry.collectorState === 'ok')) {
    return (
      <span className="inline-flex items-center gap-1 rounded-full border border-success/50 px-2 py-0.5 text-xs text-success">
        <CircleCheck aria-hidden="true" className="size-3.5" />
        Live
      </span>
    );
  }
  return null;
}

/**
 * The capacity of the chosen pools (F-036): a donut of busy, idle, offline, and disabled agents with
 * the total in the middle, and a legend list that gives the same numbers as text. Each legend row is a
 * toggle button that filters the agent table to that state (F-038); the donut itself is never filtered.
 */
export function CapacityPanel({
  scope,
  agents,
  freshness,
  driftedAgents,
  chosenState,
  onChooseState,
}: {
  /** "all pools" or the pool's name. */
  scope: string;
  agents: PooledAgent[];
  freshness: CollectionFreshness[];
  driftedAgents: number;
  /** The state the agent table is filtered to, if any (F-038). */
  chosenState: CapacityState | null;
  /** Choosing the chosen state again clears it. */
  onChooseState: (state: CapacityState) => void;
}) {
  const colors = useThemeValues(readColors);
  const capacity = useMemo(() => capacityStates(agents), [agents]);
  const options = useMemo(() => capacityOptions(capacity, colors), [capacity, colors]);
  const label = `Agent capacity for ${scope}: ${String(capacity.total)} agents, ${capacityOrder
    .map((state) => `${String(capacity[state.key])} ${state.name.toLowerCase()}`)
    .join(', ')}`;

  return (
    <GlassCard>
      <section aria-labelledby="capacity-heading" className="flex flex-col gap-4 p-6">
        <div className="flex items-center justify-between gap-3">
          <h2 id="capacity-heading" className="text-lg font-semibold">
            Capacity
          </h2>
          <LiveBadge freshness={freshness} />
        </div>
        {capacity.total === 0 ? (
          <p className="text-sm text-muted-foreground">No agents to show.</p>
        ) : (
          <div className="flex flex-col items-center gap-6 sm:flex-row sm:items-center">
            <div className="relative w-56 shrink-0">
              <Chart options={options} label={label} height={224} />
              <div
                aria-hidden="true"
                className="pointer-events-none absolute inset-0 flex flex-col items-center justify-center"
              >
                <span className="text-3xl font-semibold tabular-nums">{capacity.total}</span>
                <span className="text-xs text-muted-foreground">agents</span>
              </div>
            </div>
            <div className="flex w-full flex-col gap-4">
              <ul aria-label="Agents by state" className="flex flex-col gap-3">
                {capacityOrder.map((state) => {
                  const count = capacity[state.key];
                  const share = capacity.total === 0 ? 0 : (count / capacity.total) * 100;
                  return (
                    <li key={state.key}>
                      <button
                        type="button"
                        aria-pressed={chosenState === state.key}
                        onClick={() => {
                          onChooseState(state.key);
                        }}
                        className={`-mx-2 flex w-[calc(100%+1rem)] flex-col gap-1 rounded-md px-2 py-1 text-left transition-colors hover:bg-glass-border/40 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent ${
                          chosenState === state.key ? 'bg-accent/10 ring-1 ring-accent/60' : ''
                        }`}
                      >
                        <span className="flex items-center justify-between gap-3 text-sm">
                          <span className="flex items-center gap-2">
                            <span
                              aria-hidden="true"
                              className={`size-2.5 rounded-full ${swatch[state.key]}`}
                            />
                            {state.name}
                          </span>
                          <span className="font-medium tabular-nums">{count}</span>
                        </span>
                        <span
                          aria-hidden="true"
                          className="h-1.5 w-full overflow-hidden rounded-full bg-glass-border"
                        >
                          <span
                            className={`block h-full rounded-full ${swatch[state.key]}`}
                            style={{ width: `${String(share)}%` }}
                          />
                        </span>
                      </button>
                    </li>
                  );
                })}
              </ul>
              <p className="text-sm text-muted-foreground">
                {driftedAgents === 0 ? (
                  'All agents on their pool’s usual version.'
                ) : (
                  <span className="inline-flex items-center gap-1 text-warning">
                    <TriangleAlert aria-hidden="true" className="size-3.5" />
                    {`${String(driftedAgents)} on another version`}
                  </span>
                )}
              </p>
              <p className="text-sm text-muted-foreground">
                <span className="font-medium text-foreground">Operating systems: </span>
                {osLine(agents)}
              </p>
            </div>
          </div>
        )}
      </section>
    </GlassCard>
  );
}
