import { Hourglass, LoaderCircle, Rocket } from 'lucide-react';

import { durationSince } from '@/features/agents/format';
import type { ActiveDeploymentsResponse } from '@/features/environments/api';

import { wallType } from './wall-layout';

/** Two names side by side: one row, so the card never cuts a name in half. */
const named = 2;

/**
 * Deployments (F-086, F-088): production deployments finished today, those in progress and waiting now, and the
 * longest running few by name.
 */
export function DeploymentsCard({
  active,
  productionToday,
  now,
  names = true,
}: {
  active: ActiveDeploymentsResponse | undefined;
  productionToday: number | null | undefined;
  now: number;
  /** False when the wall has no room for the line of names (F-097): the counts stay, nothing is cut off. */
  names?: boolean;
}) {
  const running = (active?.deployments ?? [])
    .filter((deployment) => deployment.state === 'inProgress')
    .slice(0, named);
  return (
    <section
      aria-labelledby="wall-deployments"
      className="flex min-h-0 flex-col gap-[calc(0.8*var(--wu))] overflow-hidden rounded-2xl border border-glass-border bg-glass px-[calc(2*var(--wu))] py-[calc(0.8*var(--wu))]"
    >
      <div className="flex items-center gap-[calc(2*var(--wu))]">
        <h2
          id="wall-deployments"
          className="flex w-[calc(9*var(--wu))] shrink-0 flex-col items-start gap-0.5 font-semibold leading-tight"
          style={{ fontSize: wallType.small }}
        >
          <Rocket aria-hidden="true" className="size-[1em] shrink-0" />
          Deployments
        </h2>
        <dl className="grid flex-1 grid-cols-3 gap-[calc(1.5*var(--wu))]">
          <Figure label="To production today" value={productionToday} />
          <Figure label="In progress" value={active?.inProgress} />
          <Figure label="Waiting" value={active?.waiting} />
        </dl>
      </div>
      {names && running.length > 0 && (
        <ul
          className="grid min-h-0 grid-cols-2 gap-x-[calc(2*var(--wu))] gap-y-[calc(0.3*var(--wu))] overflow-hidden"
          style={{ fontSize: wallType.small }}
        >
          {running.map((deployment) => (
            <li
              key={`${deployment.project}-${deployment.pipeline}-${deployment.environment}-${deployment.queueTime ?? ''}`}
              className="flex min-w-0 items-center gap-2"
            >
              <LoaderCircle
                aria-hidden="true"
                className="size-[1em] shrink-0 text-accent motion-safe:animate-spin"
              />
              <span className="truncate font-medium">{deployment.releaseName ?? deployment.pipeline}</span>
              <span className="shrink-0 text-muted-foreground">
                {`to ${deployment.environment}${deployment.startTime === null ? '' : `, ${durationSince(deployment.startTime, now)}`}`}
              </span>
            </li>
          ))}
        </ul>
      )}
      {names && active?.inProgress === 0 && active.waiting > 0 && (
        <p className="flex items-center gap-2 text-muted-foreground" style={{ fontSize: wallType.small }}>
          <Hourglass aria-hidden="true" className="size-[1em] motion-safe:animate-pulse" />
          {`${String(active.waiting)} waiting to start`}
        </p>
      )}
    </section>
  );
}

function Figure({ label, value }: { label: string; value: number | null | undefined }) {
  return (
    <div className="flex flex-col">
      <dt className="truncate text-muted-foreground" style={{ fontSize: wallType.small }}>
        {label}
      </dt>
      <dd className="font-bold tabular-nums" style={{ fontSize: wallType.figure }}>
        {value === null || value === undefined ? '–' : String(value)}
      </dd>
    </div>
  );
}
