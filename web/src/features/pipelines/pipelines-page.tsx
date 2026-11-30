import { CircleCheck, Clock, ExternalLink, Timer, TriangleAlert, Workflow } from 'lucide-react';
import { useCallback, type ReactNode } from 'react';
import { Link } from 'react-router';

import { PageHeader } from '@/app/page-header';
import { CollectionFilter, NotCollected, useCollectionFilter } from '@/components/collection-filter';
import { EmptyState } from '@/components/empty-state';
import { GlassCard } from '@/components/ui/glass-card';
import { isAdmin, useCurrentUser } from '@/features/auth/current-user';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { ErrorPanel, Loading, StaleBanner } from '@/features/ops/board-states';
import { FreshnessNote } from '@/features/ops/freshness';
import { formatWait } from '@/features/queue/format';
import { useArrivals } from '@/lib/use-arrivals';
import { useSearchValue } from '@/lib/use-search-value';
import { cn } from '@/lib/utils';

import { useRunningPipelines, type RunningPipeline, type RunningPipelinesResponse } from './api';
import { attentionRuns, runStatus, summarize, type RunSummary } from './run-status';
import { ElapsedBar, RunTable, StatusBadge, runKey, runName, statusTint } from './run-table';
import { StageStrip } from './stage-strip';

const title = 'Pipelines';
const summary = 'Pipeline runs in progress.';

/**
 * Running pipelines (F-032) for the connection chosen in the header: each run with its stages,
 * elapsed time against its typical time, a stuck mark, and a link to the run; refreshed every 15
 * seconds; the project filter is kept in the address.
 */
export function PipelinesPage() {
  const user = useCurrentUser();
  const { connections, current } = useSelectedConnection();
  const collectionFilter = useCollectionFilter();
  const [project, setProject] = useSearchValue('project');
  const runs = useRunningPipelines(current?.id, project, collectionFilter.collection);

  return (
    <div className="mx-auto min-w-0 max-w-6xl">
      <PageHeader
        title={title}
        summary={summary}
        actions={<CollectionFilter filter={collectionFilter} resets={['project']} />}
      />
      {render()}
    </div>
  );

  function render() {
    if (connections.isPending) {
      return <Loading label="Loading pipelines" />;
    }
    if (connections.isError) {
      return (
        <ErrorPanel message="Connections could not be loaded." onRetry={() => void connections.refetch()} />
      );
    }
    if (current === undefined) {
      return (
        <EmptyState icon={Workflow} title="No Azure DevOps connection yet">
          {isAdmin(user.data) ? (
            <p>
              Running pipelines appear here once a connection is added.{' '}
              <Link to="/settings" className="font-medium text-accent underline-offset-4 hover:underline">
                Add a connection in Settings
              </Link>
            </p>
          ) : (
            <p>Ask an administrator to add a connection to Azure DevOps.</p>
          )}
        </EmptyState>
      );
    }
    if (runs.isPending) {
      return <Loading label="Loading pipelines" />;
    }
    if (runs.isError) {
      return (
        <ErrorPanel message="Running pipelines could not be loaded." onRetry={() => void runs.refetch()} />
      );
    }
    return <Board data={runs.data} project={project} onProject={setProject} />;
  }
}

function Board({
  data,
  project,
  onProject,
}: {
  data: RunningPipelinesResponse;
  project: string;
  onProject: (project: string) => void;
}) {
  const neverCollected = data.freshness.every((freshness) => freshness.asOf === null);
  // A project in the address that is not listed still shows as chosen, so the filter never lies.
  const projects =
    project !== '' && !data.projects.includes(project) ? [...data.projects, project] : data.projects;
  // Elapsed time is live from each run's start; recomputed with every refresh.
  const elapsedOf = useCallback((run: RunningPipeline) => elapsedSeconds(run), []);
  const [group, setGroup] = useSearchValue('group');
  const attention = attentionRuns(data.runs, elapsedOf);
  // Runs that just appeared, and runs that just started needing attention, are each drawn to the eye once.
  const arrived = useArrivals(data.runs.map(runKey));
  const newlyNeedingAttention = useArrivals(attention.map(runKey));

  return (
    <div className="flex min-w-0 flex-col gap-6">
      <FreshnessNote freshness={data.freshness} />
      <StaleBanner freshness={data.freshness} />
      {neverCollected ? (
        <NotCollected icon={Workflow}>
          <p>
            The collector reads this connection&apos;s builds every minute. Running pipelines appear here
            after its first run.
          </p>
        </NotCollected>
      ) : (
        <>
          <label className="flex items-center gap-2 self-start text-sm">
            <span>Project</span>
            <select
              value={project}
              onChange={(event) => {
                onProject(event.target.value);
              }}
              className="h-9 rounded-md border border-control-border bg-surface px-2 text-sm"
            >
              <option value="">All projects</option>
              {projects.map((name) => (
                <option key={name} value={name}>
                  {name}
                </option>
              ))}
            </select>
          </label>
          {data.runs.length === 0 ? (
            <EmptyState icon={Workflow} title="Nothing is running right now.">
              <p>
                {project === ''
                  ? 'No pipeline runs are in progress.'
                  : `No ${project} pipeline runs are in progress.`}
              </p>
            </EmptyState>
          ) : (
            <>
              <SummaryTiles summary={summarize(data.runs, elapsedOf)} />
              <Attention runs={attention} elapsedOf={elapsedOf} alerting={newlyNeedingAttention} />
              <GlassCard className="min-w-0">
                <section aria-labelledby="all-running" className="flex min-w-0 flex-col gap-4 p-6">
                  <h2 id="all-running" className="text-lg font-semibold">
                    {`All running (${String(data.runs.length)})`}
                  </h2>
                  <RunTable
                    runs={data.runs}
                    elapsedOf={elapsedOf}
                    arrived={arrived}
                    grouped={group === 'project'}
                    onGrouped={(grouped) => {
                      setGroup(grouped ? 'project' : '');
                    }}
                  />
                </section>
              </GlassCard>
            </>
          )}
        </>
      )}
    </div>
  );
}

/** Elapsed time, live from the start time when known, else as of the capture. */
function elapsedSeconds(run: RunningPipeline): number | null {
  if (run.startTime !== null) {
    return Math.max(0, (Date.now() - new Date(run.startTime).getTime()) / 1000);
  }
  return run.elapsedSeconds;
}

/** Four tiles: running (with a live pulse), stuck, over typical, and the longest run. */
function SummaryTiles({ summary }: { summary: RunSummary }) {
  return (
    <section aria-label="Summary" className="grid grid-cols-2 gap-4 lg:grid-cols-4">
      <Tile
        label="Running"
        value={String(summary.running)}
        icon={
          <span aria-hidden="true" className="relative flex size-3">
            <span className="absolute inline-flex size-full rounded-full bg-accent opacity-60 motion-safe:animate-ping" />
            <span className="relative inline-flex size-3 rounded-full bg-accent" />
          </span>
        }
      />
      <Tile
        label="Stuck"
        value={String(summary.stuck)}
        tone={summary.stuck > 0 ? 'text-warning' : undefined}
        icon={
          summary.stuck > 0 ? (
            <TriangleAlert aria-hidden="true" className="size-5 text-warning motion-safe:animate-pulse" />
          ) : (
            <CircleCheck aria-hidden="true" className="size-5 text-success" />
          )
        }
      />
      <Tile
        label="Over typical"
        value={String(summary.overTypical)}
        tone={summary.overTypical > 0 ? 'text-warning' : undefined}
        icon={
          <Timer
            aria-hidden="true"
            className={summary.overTypical > 0 ? 'size-5 text-warning' : 'size-5 text-muted-foreground'}
          />
        }
      />
      <Tile
        label="Longest"
        value={summary.longestSeconds === null ? '—' : formatWait(summary.longestSeconds)}
        icon={<Clock aria-hidden="true" className="size-5 text-muted-foreground" />}
      />
    </section>
  );
}

function Tile({
  label,
  value,
  icon,
  tone,
}: {
  label: string;
  value: string;
  icon: ReactNode;
  tone?: string | undefined;
}) {
  return (
    <GlassCard>
      <div role="group" aria-label={label} className="flex flex-col gap-2 p-4">
        <p className="flex items-center justify-between gap-2 text-sm text-muted-foreground">
          {label}
          {icon}
        </p>
        <p
          className={
            tone === undefined
              ? 'text-2xl font-semibold tabular-nums'
              : `text-2xl font-semibold tabular-nums ${tone}`
          }
        >
          {value}
        </p>
      </div>
    </GlassCard>
  );
}

/** Stuck runs first, then those furthest over their typical time; the rest are in the table. */
function Attention({
  runs,
  elapsedOf,
  alerting,
}: {
  runs: RunningPipeline[];
  elapsedOf: (run: RunningPipeline) => number | null;
  /** Runs that just started needing attention: their card pulses once. */
  alerting: Set<string>;
}) {
  const shown = runs.slice(0, ATTENTION_LIMIT);
  return (
    <section aria-labelledby="needs-attention" className="flex min-w-0 flex-col gap-3">
      <h2 id="needs-attention" className="text-lg font-semibold">
        Needs attention
      </h2>
      {runs.length === 0 ? (
        <p className="flex items-center gap-2 text-sm text-muted-foreground">
          <CircleCheck aria-hidden="true" className="size-4 text-success" />
          All runs are within their usual time.
        </p>
      ) : (
        <>
          <ul className="grid min-w-0 gap-4 md:grid-cols-2 xl:grid-cols-3">
            {shown.map((run) => (
              <li key={runKey(run)} className="min-w-0">
                <AttentionCard run={run} elapsed={elapsedOf(run)} alerting={alerting.has(runKey(run))} />
              </li>
            ))}
          </ul>
          {runs.length > shown.length ? (
            <p className="text-sm text-muted-foreground">{`And ${String(runs.length - shown.length)} more in the table below.`}</p>
          ) : null}
        </>
      )}
    </section>
  );
}

const ATTENTION_LIMIT = 6;

function AttentionCard({
  run,
  elapsed,
  alerting,
}: {
  run: RunningPipeline;
  elapsed: number | null;
  alerting: boolean;
}) {
  const name = runName(run);
  const timing =
    elapsed === null
      ? 'Elapsed time unknown'
      : run.typicalSeconds === null
        ? `Running ${formatWait(elapsed)}, no typical time yet`
        : `Running ${formatWait(elapsed)}, usually ${formatWait(run.typicalSeconds)}`;
  return (
    <GlassCard
      className={cn(
        'h-full',
        run.stuck ? 'border-warning/60' : 'border-warning/30',
        statusTint[runStatus(run, elapsed)],
        alerting && 'app-alert',
      )}
    >
      <article aria-label={name} className="flex min-w-0 flex-col gap-3 p-5">
        <div className="flex flex-wrap items-start justify-between gap-2">
          <div className="flex min-w-0 flex-col gap-0.5">
            <h3 className="truncate font-semibold">{name}</h3>
            <p className="text-xs text-muted-foreground">{run.project}</p>
          </div>
          <div className="flex items-center gap-3">
            <StatusBadge status={runStatus(run, elapsed)} />
            <a
              href={run.url}
              target="_blank"
              rel="noopener noreferrer"
              aria-label={`Open ${name} in Azure DevOps`}
              className="inline-flex items-center gap-1 text-sm font-medium text-accent underline-offset-4 hover:underline"
            >
              Open
              <ExternalLink aria-hidden="true" className="size-3.5" />
            </a>
          </div>
        </div>
        <StageStrip stages={run.stages} label={`Stages of ${name}`} />
        <div className="flex flex-col gap-1">
          <p className="text-sm text-muted-foreground">{timing}</p>
          <ElapsedBar elapsed={elapsed} typical={run.typicalSeconds} stuck={run.stuck} />
        </div>
      </article>
    </GlassCard>
  );
}
