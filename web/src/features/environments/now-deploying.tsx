import { ChevronDown, Hourglass, LoaderCircle, Rocket } from 'lucide-react';
import { useId, useState } from 'react';

import { GlassCard } from '@/components/ui/glass-card';
import { durationSince, humanize } from '@/features/agents/format';
import { ErrorPanel, Loading, StaleBanner } from '@/features/ops/board-states';
import { cn } from '@/lib/utils';

import { useActiveDeployments, type ActiveDeployment, type ActiveDeploymentsResponse } from './api';

/**
 * Deployments in progress and waiting (F-088) for the Environments page: running ones longest running first, then
 * waiting ones longest waiting first, each with its environment or stage, pipeline, and how long it has run or waited.
 * Collapsed by default (the user's choice at review); the header always says how many are in progress and waiting.
 * The wall (F-086) reads the same endpoint.
 */
export function NowDeploying({ connectionId, collection }: { connectionId: string; collection: string }) {
  const active = useActiveDeployments(connectionId, collection);
  const [open, setOpen] = useState(false);
  const bodyId = useId();
  const running = active.data !== undefined && active.data.inProgress > 0;

  return (
    <GlassCard>
      <section aria-labelledby="now-deploying" className="flex flex-col gap-3 p-5">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 id="now-deploying" className="text-base font-semibold">
            <button
              type="button"
              aria-expanded={open}
              aria-controls={bodyId}
              onClick={() => {
                setOpen((value) => !value);
              }}
              className="inline-flex items-center gap-2 rounded-md hover:text-accent focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
            >
              <ChevronDown
                aria-hidden="true"
                className={cn(
                  'size-4 transition-transform motion-reduce:transition-none',
                  open ? '' : '-rotate-90',
                )}
              />
              {running ? (
                <LoaderCircle aria-hidden="true" className="size-4 text-accent motion-safe:animate-spin" />
              ) : (
                <Rocket aria-hidden="true" className="size-4 text-accent" />
              )}
              Now deploying
            </button>
          </h2>
          <p className="text-sm text-muted-foreground">{summary()}</p>
        </div>
        <div id={bodyId} hidden={!open} className="flex flex-col gap-3">
          {open && body()}
        </div>
      </section>
    </GlassCard>
  );

  /** One line for the header, shown open or closed. */
  function summary(): string {
    if (active.isPending) {
      return 'Loading…';
    }
    if (active.isError) {
      return 'Could not be loaded';
    }
    return summaryOf(active.data);
  }

  function body() {
    if (active.isPending) {
      return <Loading label="Loading deployments in progress" plain />;
    }
    if (active.isError) {
      return (
        <ErrorPanel
          message="Deployments in progress could not be loaded."
          onRetry={() => void active.refetch()}
          plain
        />
      );
    }
    const data = active.data;
    const collected = data.freshness.some((freshness) => freshness.collectorState !== 'never');
    let content;
    if (!collected) {
      content = (
        <p className="text-sm text-muted-foreground">
          The collector checks for deployments in progress every minute. They appear here after its first run.
        </p>
      );
    } else if (data.projectsRead === 0) {
      content = (
        <p className="text-sm text-muted-foreground">
          No environment or release pipeline to watch yet. Projects are watched once the collector has found
          their environments and deployments.
        </p>
      );
    } else if (data.deployments.length === 0) {
      content = <p className="text-sm text-muted-foreground">Nothing deploying right now.</p>;
    } else {
      content = (
        <ul className="flex flex-col divide-y divide-glass-border">
          {data.deployments.map((deployment) => (
            <Row
              key={`${deployment.collection}|${deployment.project}|${deployment.kind}|${deployment.environment}|${deployment.pipeline}|${deployment.queueTime ?? ''}|${deployment.startTime ?? ''}`}
              deployment={deployment}
              showCollection={data.freshness.length > 1}
            />
          ))}
        </ul>
      );
    }
    return (
      <>
        <StaleBanner freshness={data.freshness} />
        {content}
      </>
    );
  }
}

function summaryOf(data: ActiveDeploymentsResponse): string {
  if (!data.freshness.some((freshness) => freshness.collectorState !== 'never')) {
    return 'Not checked yet';
  }
  if (data.projectsRead === 0) {
    return 'Nothing to watch yet';
  }
  if (data.deployments.length === 0) {
    return 'Nothing deploying right now';
  }
  return `${String(data.inProgress)} in progress · ${String(data.waiting)} waiting`;
}

function Row({ deployment, showCollection }: { deployment: ActiveDeployment; showCollection: boolean }) {
  const running = deployment.state === 'inProgress';
  const since = running ? deployment.startTime : deployment.queueTime;
  const waitingFor =
    deployment.operationStatus !== null && deployment.operationStatus !== ''
      ? humanize(deployment.operationStatus)
      : 'Waiting';
  const where = [deployment.project, showCollection ? deployment.collection : null]
    .filter(Boolean)
    .join(' · ');
  return (
    <li className="flex flex-wrap items-center gap-x-4 gap-y-1 py-2.5 text-sm">
      <span className="inline-flex w-44 items-center gap-2 font-medium">
        {running ? (
          <LoaderCircle aria-hidden="true" className="size-4 shrink-0 text-accent motion-safe:animate-spin" />
        ) : (
          <Hourglass aria-hidden="true" className="size-4 shrink-0 text-warning motion-safe:animate-pulse" />
        )}
        {running ? 'Deploying' : waitingFor}
      </span>
      <span className="min-w-0 flex-1">
        <span className="font-medium">{deployment.environment}</span>
        <span className="text-muted-foreground">{' ← '}</span>
        <span>{deployment.pipeline}</span>
        {deployment.releaseName !== null && (
          <span className="text-muted-foreground">{` (${deployment.releaseName})`}</span>
        )}
        <span className="block text-xs text-muted-foreground">{where}</span>
      </span>
      <span className="tabular-nums text-muted-foreground">
        {since === null ? '' : `${running ? 'for' : 'waiting'} ${durationSince(since)}`}
      </span>
    </li>
  );
}
