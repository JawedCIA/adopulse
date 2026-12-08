import type { OverviewResponse } from '@/features/overview/api';
import { dotsFor } from '@/features/overview/flow-dots';
import { cn } from '@/lib/utils';

import { wallType } from './wall-layout';

/** The platform flow Queue → Agents → Running → Results (the Overview's), with dots that travel as work flows. */
export function WallFlow({ overview }: { overview: OverviewResponse }) {
  const { queue, agents, running, results } = overview;
  const stages = [
    { name: 'Queue', value: queue.queued, note: 'queued' },
    { name: 'Agents', value: agents.busy, note: 'busy' },
    { name: 'Running', value: running.running, note: 'running' },
    {
      name: 'Succeeded, 1 h',
      value: results.succeededLastHour,
      note: `${String(results.failedLastHour)} failed`,
    },
  ];
  const activity = [queue.queued, agents.busy, results.succeededLastHour + results.failedLastHour];
  const label = [
    `${String(queue.queued)} jobs queued`,
    `${String(agents.busy)} agents busy`,
    `${String(running.running)} runs running`,
    `${String(results.succeededLastHour)} succeeded and ${String(results.failedLastHour)} failed in the last hour`,
  ].join(', ');
  return (
    <section
      aria-label={`Platform flow. ${label}.`}
      className="flex min-h-0 items-center gap-[calc(2*var(--wu))] rounded-2xl border border-glass-border bg-glass px-[calc(2*var(--wu))] py-[calc(0.8*var(--wu))]"
    >
      <h2
        aria-hidden="true"
        className="w-[calc(9*var(--wu))] shrink-0 font-semibold leading-tight"
        style={{ fontSize: wallType.small }}
      >
        Platform flow
      </h2>
      <div aria-hidden="true" className="flex flex-1 items-center gap-[calc(0.6*var(--wu))]">
        {stages.map((stage, index) => (
          <div key={stage.name} className="flex min-w-0 flex-1 items-center gap-[calc(0.6*var(--wu))]">
            {index > 0 && <Link dots={dotsFor(activity[index - 1] ?? 0)} />}
            <div className="flex min-w-0 flex-1 flex-col">
              <span className="truncate text-muted-foreground" style={{ fontSize: wallType.small }}>
                {stage.name}
              </span>
              <span className="font-bold tabular-nums leading-tight" style={{ fontSize: wallType.figure }}>
                {stage.value}
              </span>
              <span
                className={cn(
                  'truncate text-muted-foreground',
                  stage.name === 'Succeeded, 1 h' && results.failedLastHour > 0 && 'text-failure',
                )}
                style={{ fontSize: wallType.small }}
              >
                {stage.note}
              </span>
            </div>
          </div>
        ))}
      </div>
    </section>
  );
}

function Link({ dots }: { dots: number }) {
  return (
    <svg
      viewBox="0 0 72 16"
      className="h-[calc(1.6*var(--wu))] w-[calc(5*var(--wu))] shrink-0"
      data-dots={dots}
    >
      <line x1="4" y1="8" x2="68" y2="8" className="stroke-glass-border" strokeWidth="2" />
      <path d="M62 3 L68 8 L62 13" className="fill-none stroke-glass-border" strokeWidth="2" />
      {Array.from({ length: dots }, (_, index) => (
        <circle
          key={index}
          cx="6"
          cy="8"
          r="3"
          className={cn('app-flow-dot fill-accent', index > 0 && `app-flow-dot-${String(index + 1)}`)}
        />
      ))}
    </svg>
  );
}
