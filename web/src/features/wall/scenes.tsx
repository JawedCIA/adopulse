import { CircleX, Gauge, Hourglass, LoaderCircle, Rocket, TriangleAlert, Workflow } from 'lucide-react';

import { durationSince, humanize } from '@/features/agents/format';
import type { ActiveDeployment, EnvironmentSummary } from '@/features/environments/api';
import type { FailedRun } from '@/features/failures/api';
import type { PipelineStage, RunningPipeline } from '@/features/pipelines/api';
import { areaName, formatMs, formatShare } from '@/features/platform/api';
import { stageLook } from '@/features/pipelines/stage-strip';
import { cn } from '@/lib/utils';

import type { Orientation } from './wall-layout';
import { wallType } from './wall-layout';
import { slowestAreas } from './wall-response';
import { WallResponseChart, type ResponseQuery } from './wall-response-chart';

// The focus scenes of F-087: each fills the wall under its header and attention banner.

const listLimit = 10;

/** Running now, with each run's stages, and the newest failed runs of the last 24 hours. */
export function PipelinesScene({
  running,
  failed,
  orientation,
  now,
}: {
  running: RunningPipeline[];
  failed: FailedRun[];
  orientation: Orientation;
  now: number;
}) {
  return (
    <SceneGrid orientation={orientation} label="Pipelines">
      <Panel title={`Running now: ${String(running.length)}`} icon={Workflow}>
        {running.length === 0 ? (
          <Empty>Nothing is running.</Empty>
        ) : (
          <List more={running.length - listLimit} what="running">
            {running.slice(0, listLimit).map((run) => (
              <li
                key={`${run.collection}/${String(run.buildId)}`}
                className="flex min-w-0 flex-col gap-[calc(0.3*var(--wu))]"
              >
                <span className="flex min-w-0 items-baseline gap-[calc(1*var(--wu))]">
                  <LoaderCircle
                    aria-hidden="true"
                    className="size-[1em] shrink-0 self-center text-accent motion-safe:animate-spin"
                  />
                  <span className="truncate font-semibold">{`${run.pipelineName} #${run.buildNumber}`}</span>
                  <span className="shrink-0 text-muted-foreground" style={{ fontSize: wallType.small }}>
                    {`${run.project}${run.startTime === null ? '' : `, ${durationSince(run.startTime, now)}`}`}
                  </span>
                  {run.stuck && (
                    <span
                      className="flex shrink-0 items-center gap-1 font-semibold text-warning"
                      style={{ fontSize: wallType.small }}
                    >
                      <TriangleAlert aria-hidden="true" className="size-[1em]" />
                      Taking long
                    </span>
                  )}
                </span>
                <Stages stages={run.stages} />
              </li>
            ))}
          </List>
        )}
      </Panel>
      <Panel title="Latest failures, 24 h" icon={CircleX} tone="failure">
        {failed.length === 0 ? (
          <Empty>No failed runs in the last 24 hours.</Empty>
        ) : (
          <List more={0} what="failed">
            {failed.slice(0, listLimit).map((run) => (
              <li
                key={`${run.collection}/${String(run.buildId)}`}
                className="flex min-w-0 items-baseline gap-[calc(1*var(--wu))]"
              >
                <CircleX aria-hidden="true" className="size-[1em] shrink-0 self-center text-failure" />
                <span className="truncate font-semibold">{`${run.pipelineName} #${run.buildNumber}`}</span>
                <span className="min-w-0 truncate text-muted-foreground" style={{ fontSize: wallType.small }}>
                  {[
                    run.project,
                    run.failedTask ?? run.failedStage,
                    `${durationSince(run.finishTime, now)} ago`,
                  ]
                    .filter((part) => part !== null)
                    .join(' · ')}
                </span>
              </li>
            ))}
          </List>
        )}
      </Panel>
    </SceneGrid>
  );
}

/** Each environment that was ever deployed to, Production first, then by its last deployment, newest first. */
export function lastDeployments(environments: EnvironmentSummary[]) {
  return environments
    .flatMap((environment) =>
      environment.lastDeployment === null ? [] : [{ ...environment, last: environment.lastDeployment }],
    )
    .sort(
      (a, b) =>
        Number(b.tier === 'Production') - Number(a.tier === 'Production') ||
        b.last.finishTime.localeCompare(a.last.finishTime),
    );
}

/** Deployments in progress and waiting now (F-088), and each environment's last deployment (F-068). */
export function DeploymentsScene({
  active,
  environments,
  orientation,
  now,
}: {
  active: ActiveDeployment[];
  environments: EnvironmentSummary[];
  orientation: Orientation;
  now: number;
}) {
  const latest = lastDeployments(environments);
  return (
    <SceneGrid orientation={orientation} label="Deployments">
      <Panel title={`Deploying now: ${String(active.length)}`} icon={Rocket}>
        {active.length === 0 ? (
          <Empty>Nothing is deploying or waiting.</Empty>
        ) : (
          <List more={active.length - listLimit} what="deploying">
            {active.slice(0, listLimit).map((deployment) => {
              const waiting = deployment.state === 'waiting';
              const Icon = waiting ? Hourglass : LoaderCircle;
              const since = waiting ? deployment.queueTime : deployment.startTime;
              return (
                <li
                  key={`${deployment.collection}-${deployment.project}-${deployment.pipeline}-${deployment.environment}-${deployment.queueTime ?? ''}`}
                  className="flex min-w-0 items-baseline gap-[calc(1*var(--wu))]"
                >
                  <Icon
                    aria-hidden="true"
                    className={cn(
                      'size-[1em] shrink-0 self-center',
                      waiting
                        ? 'text-warning motion-safe:animate-pulse'
                        : 'text-accent motion-safe:animate-spin',
                    )}
                  />
                  <span className="truncate font-semibold">
                    {deployment.releaseName ?? deployment.pipeline}
                  </span>
                  <span className="shrink-0 text-muted-foreground" style={{ fontSize: wallType.small }}>
                    {`${waiting ? 'waiting for' : 'to'} ${deployment.environment}${since === null ? '' : `, ${durationSince(since, now)}`}`}
                  </span>
                </li>
              );
            })}
          </List>
        )}
      </Panel>
      <Panel title="Last deployment per environment" icon={Rocket}>
        {latest.length === 0 ? (
          <Empty>No environment deployed to yet.</Empty>
        ) : (
          <List more={latest.length - listLimit} what="environments">
            {latest.slice(0, listLimit).map((environment) => (
              <li
                key={`${environment.collection}-${environment.project}-${environment.kind}-${String(environment.environmentId)}`}
                className="flex min-w-0 items-baseline gap-[calc(1*var(--wu))]"
              >
                <span
                  className={cn('shrink-0 font-semibold', environment.tier === 'Production' && 'text-accent')}
                >
                  {environment.name}
                </span>
                <span className="min-w-0 truncate" style={{ fontSize: wallType.small }}>
                  {environment.last.pipeline}
                </span>
                <span
                  className={cn(
                    'ml-auto shrink-0 font-semibold',
                    environment.last.result === 'succeeded' ? 'text-success' : 'text-failure',
                  )}
                  style={{ fontSize: wallType.small }}
                >
                  {humanize(environment.last.result)}
                </span>
                <span className="shrink-0 text-muted-foreground" style={{ fontSize: wallType.small }}>
                  {`${durationSince(environment.last.finishTime, now)} ago`}
                </span>
              </li>
            ))}
          </List>
        )}
      </Panel>
    </SceneGrid>
  );
}

const number = new Intl.NumberFormat('en');

/**
 * The Platform scene (F-097): the Platform page's four figures for the last 24 hours, its response-time chart drawn
 * large, and the three slowest API areas.
 */
export function PlatformScene({
  response,
  orientation,
  viewportHeight,
}: {
  response: ResponseQuery;
  orientation: Orientation;
  viewportHeight: number;
}) {
  const data = response.data;
  const figures = [
    { label: 'Availability, 24 h', value: formatShare(data?.availability ?? null) },
    { label: 'Response time, p95', value: formatMs(data?.overall.p95Ms ?? null) },
    { label: 'Error rate', value: formatShare(data?.overall.errorRate ?? null) },
    { label: 'Throttled', value: data === undefined ? '–' : number.format(data.overall.throttled) },
  ];
  const slowest = slowestAreas(data?.areas ?? []);
  return (
    <section aria-label="Platform" className="flex h-full min-h-0 flex-col gap-[calc(1.5*var(--wu))]">
      <dl className="grid grid-cols-4 gap-[calc(1.5*var(--wu))]">
        {figures.map((figure) => (
          <div
            key={figure.label}
            className="flex flex-col rounded-2xl border border-glass-border bg-glass px-[calc(2*var(--wu))] py-[calc(1.2*var(--wu))]"
          >
            <dt className="text-muted-foreground" style={{ fontSize: wallType.label }}>
              {figure.label}
            </dt>
            <dd className="font-bold tabular-nums" style={{ fontSize: wallType.figure }}>
              {figure.value}
            </dd>
          </div>
        ))}
      </dl>
      <div
        className={cn(
          'grid min-h-0 flex-1 gap-[calc(1.5*var(--wu))]',
          orientation === 'landscape'
            ? 'grid-cols-[minmax(0,2fr)_minmax(0,1fr)]'
            : 'grid-rows-[minmax(0,2fr)_minmax(0,1fr)]',
        )}
      >
        <div className="min-h-0 rounded-2xl border border-glass-border bg-glass p-[calc(2*var(--wu))]">
          <WallResponseChart response={response} viewportHeight={viewportHeight} scale={1.5} />
        </div>
        <Panel title="Slowest areas, p95" icon={Gauge}>
          {slowest.length === 0 ? (
            <Empty>No areas answered in the last 24 hours.</Empty>
          ) : (
            <List more={0} what="areas">
              {slowest.map((area) => (
                <li
                  key={area.area}
                  className="flex min-w-0 items-baseline justify-between gap-[calc(1*var(--wu))]"
                >
                  <span className="truncate font-semibold">{areaName(area.area)}</span>
                  <span className="shrink-0 font-bold tabular-nums">{formatMs(area.p95Ms)}</span>
                  <span className="sr-only">{`, ${number.format(area.requests)} requests`}</span>
                </li>
              ))}
            </List>
          )}
        </Panel>
      </div>
    </section>
  );
}

function SceneGrid({
  orientation,
  label,
  children,
}: {
  orientation: Orientation;
  label: string;
  children: React.ReactNode;
}) {
  return (
    <section
      aria-label={label}
      className={cn(
        'grid h-full min-h-0 gap-[calc(1.5*var(--wu))]',
        orientation === 'landscape' ? 'grid-cols-2' : 'grid-rows-2',
      )}
    >
      {children}
    </section>
  );
}

function Panel({
  title,
  icon: Icon,
  tone,
  children,
}: {
  title: string;
  icon: typeof Rocket;
  tone?: 'failure';
  children: React.ReactNode;
}) {
  return (
    <div className="flex min-h-0 flex-col gap-[calc(1.2*var(--wu))] overflow-hidden rounded-2xl border border-glass-border bg-glass p-[calc(2*var(--wu))]">
      <h2
        className={cn(
          'flex items-center gap-[calc(1*var(--wu))] font-semibold',
          tone === 'failure' && 'text-failure',
        )}
        style={{ fontSize: wallType.label }}
      >
        <Icon aria-hidden="true" className="size-[1em] shrink-0" />
        {title}
      </h2>
      {children}
    </div>
  );
}

function List({ more, what, children }: { more: number; what: string; children: React.ReactNode }) {
  return (
    <>
      <ul
        className="flex min-h-0 flex-col gap-[calc(1.2*var(--wu))] overflow-hidden"
        style={{ fontSize: wallType.label }}
      >
        {children}
      </ul>
      {more > 0 && (
        <p className="text-muted-foreground" style={{ fontSize: wallType.small }}>
          {`and ${String(more)} more ${what}`}
        </p>
      )}
    </>
  );
}

function Stages({ stages }: { stages: PipelineStage[] }) {
  if (stages.length === 0) {
    return null;
  }
  return (
    <ol
      className="flex flex-wrap gap-x-[calc(1.5*var(--wu))] gap-y-[calc(0.3*var(--wu))] pl-[calc(2*var(--wu))]"
      style={{ fontSize: wallType.small }}
    >
      {stages.map((stage) => {
        const look = stageLook(stage);
        const Icon = look.icon;
        return (
          <li
            key={`${String(stage.order)}-${stage.name}`}
            className="flex items-center gap-[calc(0.5*var(--wu))]"
          >
            <Icon aria-hidden="true" className={cn('size-[1em] shrink-0', look.tone, look.motion)} />
            <span>{stage.name}</span>
            <span className="sr-only">{`: ${look.label}`}</span>
          </li>
        );
      })}
    </ol>
  );
}

function Empty({ children }: { children: React.ReactNode }) {
  return (
    <p className="text-muted-foreground" style={{ fontSize: wallType.label }}>
      {children}
    </p>
  );
}
