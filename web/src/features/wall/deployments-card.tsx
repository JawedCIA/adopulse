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
}: {
  active: ActiveDeploymentsResponse | undefined;
  productionToday: number | null | undefined;
  now: number;
}) {
  const running = (active?.deployments ?? [])
    .filter((deployment) => deployment.state === 'inProgress')
    .slice(0, named);
  return (
    <section
      aria-labelledby="wall-deployments"
      className="flex min-h-0 flex-col gap-[0.8vh] overflow-hidden rounded-2xl border border-glass-border bg-glass px-[2vh] py-[0.8vh]"
    >
      <div className="flex items-center gap-[2vh]">
        <h2
          id="wall-deployments"
          className="flex w-[9vh] shrink-0 flex-col items-start gap-0.5 font-semibold leading-tight"
          style={{ fontSize: wallType.small }}
        >
          <Rocket aria-hidden="true" className="size-[1em] shrink-0" />
          Deployments
        </h2>
        <dl className="grid flex-1 grid-cols-3 gap-[1.5vh]">
          <Figure label="To production today" value={productionToday} />
          <Figure label="In progress" value={active?.inProgress} />
          <Figure label="Waiting" value={active?.waiting} />
        </dl>
      </div>
      {running.length > 0 && (
        <ul
          className="grid min-h-0 grid-cols-2 gap-x-[2vh] gap-y-[0.3vh] overflow-hidden"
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
      {active?.inProgress === 0 && active.waiting > 0 && (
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
