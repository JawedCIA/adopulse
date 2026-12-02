import { flexRender, getCoreRowModel, useReactTable, type ColumnDef } from '@tanstack/react-table';
import {
  Check,
  CircleCheck,
  ExternalLink,
  LoaderCircle,
  OctagonAlert,
  Percent,
  Workflow,
} from 'lucide-react';
import { useMemo, useState, type ReactNode } from 'react';
import { Link } from 'react-router';

import { PageHeader } from '@/app/page-header';
import {
  CollectionFilter,
  NotCollected,
  useCollectionFilter,
  useShowCollectionColumn,
} from '@/components/collection-filter';
import { EmptyState } from '@/components/empty-state';
import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import { durationSince } from '@/features/agents/format';
import { isAdmin, useCurrentUser } from '@/features/auth/current-user';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { ErrorPanel, Loading, StaleBanner } from '@/features/ops/board-states';
import { FreshnessNote } from '@/features/ops/freshness';
import { formatWait } from '@/features/queue/format';
import { useSearchValue } from '@/lib/use-search-value';
import { cn } from '@/lib/utils';

import {
  failureWindows,
  useFailedRuns,
  type FailedRun,
  type FailedRunsResponse,
  type FailingPipeline,
  type FailingTask,
  type FailureWindow,
} from './api';

const title = 'Failures';
const summary = 'Runs that failed recently.';

const windowLabel: Record<FailureWindow, string> = { '24h': 'Last 24 hours', '7d': 'Last 7 days' };
const percent = new Intl.NumberFormat(undefined, { style: 'percent', maximumFractionDigits: 1 });
const number = new Intl.NumberFormat();

/** Messages longer than this are clamped to two lines with a "Show more" button. */
const LONG_MESSAGE = 140;

/**
 * Failed pipeline runs (F-033) for the connection chosen in the header: a summary, the most failing pipelines
 * and tasks, and each failed run with where it failed, its error, and a link to it in Azure DevOps. The window
 * and the project and pipeline filters are kept in the address.
 */
export function FailuresPage() {
  const user = useCurrentUser();
  const { connections, current } = useSelectedConnection();
  const collectionFilter = useCollectionFilter();
  const [windowValue, setWindow] = useSearchValue('window');
  const [project, setProject] = useSearchValue('project');
  const [definitionValue, setDefinition] = useSearchValue('definition');
  // Only values the endpoint accepts reach it: anything else in the address falls back to the default.
  const window: FailureWindow = (failureWindows as readonly string[]).includes(windowValue)
    ? (windowValue as FailureWindow)
    : '24h';
  const definition = /^\d+$/.test(definitionValue) ? definitionValue : '';
  const runs = useFailedRuns(current?.id, { window, project, definition }, collectionFilter.collection);

  return (
    <div className="mx-auto min-w-0 max-w-6xl">
      <PageHeader
        title={title}
        summary={summary}
        actions={<CollectionFilter filter={collectionFilter} resets={['project', 'definition']} />}
      />
      {render()}
    </div>
  );

  function render() {
    if (connections.isPending) {
      return <Loading label="Loading failed runs" />;
    }
    if (connections.isError) {
      return (
        <ErrorPanel message="Connections could not be loaded." onRetry={() => void connections.refetch()} />
      );
    }
    if (current === undefined) {
      return (
        <EmptyState icon={OctagonAlert} title="No Azure DevOps connection yet">
          {isAdmin(user.data) ? (
            <p>
              Failed runs appear here once a connection is added.{' '}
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
      return <Loading label="Loading failed runs" />;
    }
    if (runs.isError) {
      return <ErrorPanel message="Failed runs could not be loaded." onRetry={() => void runs.refetch()} />;
    }
    const pages = runs.data.pages;
    const first = pages[0];
    if (first === undefined) {
      return <Loading label="Loading failed runs" />;
    }
    return (
      <Board
        data={first}
        runs={pages.flatMap((page) => page.runs)}
        window={window}
        project={project}
        definition={definition}
        onWindow={(next) => {
          setWindow(next === '24h' ? '' : next);
        }}
        onProject={(next) => {
          // A pipeline belongs to one project: a new project clears the pipeline, in the same navigation.
          setProject(next, { definition: '' });
        }}
        onDefinition={setDefinition}
        onPick={(pipeline) => {
          // Picking the chosen pipeline again clears it; another sets its project (and, while the page shows
          // several collections, its collection) in the same navigation (F-079).
          if (
            String(pipeline.definitionId) === definition &&
            (project === '' || project === pipeline.project)
          ) {
            setDefinition('');
            return;
          }
          const several = collectionFilter.collection === '' && collectionFilter.collections.length > 1;
          setProject(pipeline.project, {
            definition: String(pipeline.definitionId),
            ...(several ? { collection: pipeline.collection } : {}),
          });
        }}
        more={
          runs.hasNextPage
            ? { loading: runs.isFetchingNextPage, load: () => void runs.fetchNextPage() }
            : undefined
        }
      />
    );
  }
}

type BoardProps = {
  data: FailedRunsResponse;
  runs: FailedRun[];
  window: FailureWindow;
  project: string;
  definition: string;
  onWindow: (window: FailureWindow) => void;
  onProject: (project: string) => void;
  onDefinition: (definition: string) => void;
  onPick: (pipeline: FailingPipeline) => void;
  more: { loading: boolean; load: () => void } | undefined;
};

function Board({
  data,
  runs,
  window,
  project,
  definition,
  onWindow,
  onProject,
  onDefinition,
  onPick,
  more,
}: BoardProps) {
  const neverCollected = data.freshness.every((freshness) => freshness.asOf === null);
  // A project in the address that is not listed still shows as chosen, so the filter never lies.
  const projects =
    project !== '' && !data.projects.includes(project) ? [...data.projects, project] : data.projects;
  const pipelines = data.pipelines.filter(
    (pipeline) =>
      project === '' || pipeline.project.localeCompare(project, undefined, { sensitivity: 'base' }) === 0,
  );
  const scope = windowLabel[window].toLowerCase();

  return (
    <div className="flex min-w-0 flex-col gap-6">
      <FreshnessNote freshness={data.freshness} />
      <StaleBanner freshness={data.freshness} />
      {neverCollected ? (
        <NotCollected icon={Workflow}>
          <p>
            The collector reads this connection&apos;s builds every minute. Failed runs appear here after its
            first run.
          </p>
        </NotCollected>
      ) : (
        <>
          <div className="flex flex-wrap items-center gap-4">
            <WindowSwitch value={window} onChange={onWindow} />
            <label className="flex items-center gap-2 text-sm">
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
            <label className="flex items-center gap-2 text-sm">
              <span>Pipeline</span>
              <select
                value={definition}
                onChange={(event) => {
                  onDefinition(event.target.value);
                }}
                className="h-9 max-w-64 rounded-md border border-control-border bg-surface px-2 text-sm"
              >
                <option value="">All pipelines</option>
                {pipelines.map((pipeline) => (
                  <option
                    key={`${pipeline.project}/${String(pipeline.definitionId)}`}
                    value={String(pipeline.definitionId)}
                  >
                    {project === ''
                      ? `${pipeline.pipelineName} (${pipeline.project})`
                      : pipeline.pipelineName}
                  </option>
                ))}
              </select>
            </label>
          </div>
          <SummaryTiles data={data} />
          {data.summary.failed === 0 ? (
            <EmptyState icon={CircleCheck} title="No failed runs">
              <p>{`Nothing failed in the ${scope}.`}</p>
              {definition === '' ? null : (
                <Button
                  variant="outline"
                  className="mt-4"
                  onClick={() => {
                    onDefinition('');
                  }}
                >
                  Show all pipelines
                </Button>
              )}
            </EmptyState>
          ) : (
            <>
              <MostFailing
                pipelines={data.summary.topPipelines}
                tasks={data.summary.topTasks}
                chosen={definition === '' ? null : { project, definitionId: Number(definition) }}
                onPick={onPick}
                onClear={() => {
                  onDefinition('');
                }}
              />
              <GlassCard className="min-w-0">
                <section aria-labelledby="failed-runs" className="flex min-w-0 flex-col gap-4 p-6">
                  <h2 id="failed-runs" className="text-lg font-semibold">
                    {`Failed runs (${number.format(data.summary.failed)})`}
                  </h2>
                  <FailedRunTable runs={runs} />
                  {more === undefined ? null : (
                    <Button
                      variant="outline"
                      className="self-center"
                      disabled={more.loading}
                      onClick={more.load}
                    >
                      {more.loading ? 'Loading…' : 'Load more'}
                    </Button>
                  )}
                </section>
              </GlassCard>
            </>
          )}
        </>
      )}
    </div>
  );
}

/** 24 hours or 7 days, as a pair of toggle buttons. */
function WindowSwitch({
  value,
  onChange,
}: {
  value: FailureWindow;
  onChange: (window: FailureWindow) => void;
}) {
  return (
    <div
      role="group"
      aria-label="Time window"
      className="inline-flex rounded-md border border-control-border p-0.5"
    >
      {failureWindows.map((option) => (
        <button
          key={option}
          type="button"
          aria-pressed={option === value}
          onClick={() => {
            onChange(option);
          }}
          className={cn(
            'rounded px-3 py-1 text-sm',
            option === value ? 'bg-accent text-on-accent' : 'text-muted-foreground hover:text-foreground',
          )}
        >
          {windowLabel[option]}
        </button>
      ))}
    </div>
  );
}

function SummaryTiles({ data }: { data: FailedRunsResponse }) {
  const { failed, completed, failureRate } = data.summary;
  return (
    <section aria-label="Summary" className="grid grid-cols-1 gap-4 sm:grid-cols-3">
      <Tile
        label="Failed runs"
        value={number.format(failed)}
        tone={failed > 0 ? 'text-failure' : undefined}
        icon={
          failed > 0 ? (
            <OctagonAlert aria-hidden="true" className="size-5 text-failure motion-safe:animate-pulse" />
          ) : (
            <CircleCheck aria-hidden="true" className="size-5 text-success" />
          )
        }
      />
      <Tile
        label="Failure rate"
        value={failureRate === null ? '—' : percent.format(failureRate)}
        icon={<Percent aria-hidden="true" className="size-5 text-muted-foreground" />}
      />
      <Tile
        label="Completed runs"
        value={number.format(completed)}
        icon={<Workflow aria-hidden="true" className="size-5 text-muted-foreground" />}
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
        <p className={cn('text-2xl font-semibold tabular-nums', tone)}>{value}</p>
      </div>
    </GlassCard>
  );
}

/** The pipelines with the most failed runs (with their own rate) and the tasks runs most often fail at. */
/**
 * The most failing pipelines and tasks. Each pipeline is a button that filters the page to it (F-079): the chosen
 * one is marked with a check and bold text, and choosing it again, or Show all pipelines, clears it.
 */
function MostFailing({
  pipelines,
  tasks,
  chosen,
  onPick,
  onClear,
}: {
  pipelines: FailingPipeline[];
  tasks: FailingTask[];
  chosen: { project: string; definitionId: number } | null;
  onPick: (pipeline: FailingPipeline) => void;
  onClear: () => void;
}) {
  const isChosen = (pipeline: FailingPipeline) =>
    chosen !== null &&
    pipeline.definitionId === chosen.definitionId &&
    (chosen.project === '' || chosen.project === pipeline.project);
  const mostTask = Math.max(1, ...tasks.map((task) => task.failed));
  return (
    <GlassCard>
      <section aria-labelledby="most-failing" className="flex flex-col gap-4 p-6">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 id="most-failing" className="text-lg font-semibold">
            Most failing
          </h2>
          {chosen === null ? null : (
            <Button variant="outline" size="sm" onClick={onClear}>
              Show all pipelines
            </Button>
          )}
        </div>
        <div className="grid gap-6 md:grid-cols-2">
          <div className="flex min-w-0 flex-col gap-2">
            <h3 className="text-sm font-medium text-muted-foreground">Pipelines</h3>
            <ol aria-label="Most failing pipelines" className="flex flex-col gap-2">
              {pipelines.map((pipeline) => {
                const rate = pipeline.completed === 0 ? 0 : pipeline.failed / pipeline.completed;
                return (
                  <li
                    key={`${pipeline.collection}/${String(pipeline.definitionId)}`}
                    className="flex min-w-0 flex-col gap-1"
                  >
                    <div className="flex items-baseline justify-between gap-2 text-sm">
                      <button
                        type="button"
                        aria-pressed={isChosen(pipeline)}
                        aria-label={`Show only ${pipeline.pipelineName}`}
                        onClick={() => {
                          onPick(pipeline);
                        }}
                        className={cn(
                          'inline-flex min-w-0 items-center gap-1.5 truncate rounded-sm text-left underline-offset-4 hover:underline',
                          isChosen(pipeline) && 'font-semibold',
                        )}
                      >
                        {isChosen(pipeline) ? (
                          <Check aria-hidden="true" className="size-3.5 shrink-0 text-accent" />
                        ) : null}
                        <span className="truncate">
                          <span className="font-medium">{pipeline.pipelineName}</span>{' '}
                          <span className="text-muted-foreground">{pipeline.project}</span>
                        </span>
                      </button>
                      <span className="shrink-0 tabular-nums">
                        {`${number.format(pipeline.failed)} of ${number.format(pipeline.completed)} (${percent.format(rate)})`}
                      </span>
                    </div>
                    <Bar share={rate} />
                  </li>
                );
              })}
            </ol>
          </div>
          <div className="flex min-w-0 flex-col gap-2">
            <h3 className="text-sm font-medium text-muted-foreground">Tasks</h3>
            {tasks.length === 0 ? (
              <p className="text-sm text-muted-foreground">Where runs failed is still being read.</p>
            ) : (
              <ol aria-label="Most failing tasks" className="flex flex-col gap-2">
                {tasks.map((task) => (
                  <li key={task.task} className="flex min-w-0 flex-col gap-1">
                    <div className="flex items-baseline justify-between gap-2 text-sm">
                      <span className="min-w-0 truncate font-medium">{task.task}</span>
                      <span className="shrink-0 tabular-nums">{`${number.format(task.failed)} failed`}</span>
                    </div>
                    <Bar share={task.failed / mostTask} />
                  </li>
                ))}
              </ol>
            )}
          </div>
        </div>
      </section>
    </GlassCard>
  );
}

function Bar({ share }: { share: number }) {
  return (
    <div aria-hidden="true" className="h-1.5 w-full overflow-hidden rounded-full bg-glass-border">
      <div
        className="h-full rounded-full bg-failure"
        style={{ width: `${String(Math.round(Math.min(1, share) * 100))}%` }}
      />
    </div>
  );
}

const columns: ColumnDef<FailedRun>[] = [
  {
    id: 'run',
    header: 'Run',
    cell: ({ row }) => (
      <a
        href={row.original.url}
        target="_blank"
        rel="noopener noreferrer"
        className="inline-flex items-center gap-1 font-medium text-accent underline-offset-4 hover:underline"
      >
        {`${row.original.pipelineName} ${row.original.buildNumber}`}
        <ExternalLink aria-hidden="true" className="size-3.5 shrink-0" />
        <span className="sr-only">(opens in Azure DevOps)</span>
      </a>
    ),
  },
  { id: 'project', header: 'Project', cell: ({ row }) => row.original.project },
  {
    id: 'finished',
    header: 'Finished',
    cell: ({ row }) => (
      <span className="whitespace-nowrap">
        <time dateTime={row.original.finishTime} title={new Date(row.original.finishTime).toLocaleString()}>
          {`${durationSince(row.original.finishTime)} ago`}
        </time>
        {row.original.durationSeconds === null ? null : (
          <span className="block text-muted-foreground">{`took ${formatWait(row.original.durationSeconds)}`}</span>
        )}
      </span>
    ),
  },
  { id: 'where', header: 'Failed at', cell: ({ row }) => <FailedAt run={row.original} /> },
  { id: 'error', header: 'Error', cell: ({ row }) => <ErrorMessage run={row.original} /> },
  { id: 'collection', accessorKey: 'collection', header: 'Collection' },
];

function FailedRunTable({ runs }: { runs: FailedRun[] }) {
  // The Collection column only when the page shows several collections (F-077).
  const showCollection = useShowCollectionColumn();
  // TanStack Table 8 returns functions React's compiler cannot memoize; the app does not use the compiler.
  // eslint-disable-next-line react-hooks/incompatible-library
  const table = useReactTable({
    data: runs,
    columns,
    state: { columnVisibility: { collection: showCollection } },
    getCoreRowModel: getCoreRowModel(),
    getRowId: (run) => `${run.collection}/${String(run.buildId)}`,
  });
  // Loaded a page at a time ("Load more"), so the runs keep the server's order and their headings do not sort (F-080).
  return (
    <div className="flex min-w-0 flex-col gap-2">
      <p className="text-xs text-muted-foreground">Newest first, a page at a time.</p>
      <div className="min-w-0 overflow-x-auto">
        <table className="w-full text-left text-sm">
          <caption className="sr-only">Failed runs, newest first</caption>
          <thead>
            {table.getHeaderGroups().map((group) => (
              <tr key={group.id} className="border-b border-glass-border">
                {group.headers.map((header) => (
                  <th
                    key={header.id}
                    scope="col"
                    className="whitespace-nowrap px-3 py-2 font-medium text-muted-foreground"
                  >
                    {flexRender(header.column.columnDef.header, header.getContext())}
                  </th>
                ))}
              </tr>
            ))}
          </thead>
          <tbody>
            {table.getRowModel().rows.map((row) => (
              <tr key={row.id} className="border-b border-glass-border align-top last:border-0">
                {row.getVisibleCells().map((cell) => (
                  <td key={cell.id} className="px-3 py-2">
                    {flexRender(cell.column.columnDef.cell, cell.getContext())}
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}

function FailedAt({ run }: { run: FailedRun }) {
  if (run.details === 'pending') {
    return (
      <span className="inline-flex items-center gap-1.5 text-muted-foreground">
        <LoaderCircle aria-hidden="true" className="size-3.5 motion-safe:animate-spin" />
        Reading details…
      </span>
    );
  }
  if (run.details === 'unavailable' || run.failedTask === null) {
    return <span className="text-muted-foreground">Details not available</span>;
  }
  const path = [run.failedStage, run.failedJob].filter((part): part is string => part !== null);
  return (
    <span className="flex min-w-0 flex-col">
      <span className="inline-flex items-center gap-1.5 font-medium">
        <OctagonAlert aria-hidden="true" className="size-3.5 shrink-0 text-failure" />
        {run.failedTask}
      </span>
      {path.length === 0 ? null : <span className="text-muted-foreground">{path.join(' › ')}</span>}
    </span>
  );
}

/** The error as text, two lines at most until "Show more". */
function ErrorMessage({ run }: { run: FailedRun }) {
  const [open, setOpen] = useState(false);
  const message = run.message;
  const long = useMemo(() => message !== null && message.length > LONG_MESSAGE, [message]);
  if (message === null) {
    return <span className="text-muted-foreground">—</span>;
  }
  return (
    <div className="flex min-w-48 max-w-md flex-col items-start gap-1">
      <p className={cn('break-words', long && !open && 'line-clamp-2')}>{message}</p>
      {long ? (
        <button
          type="button"
          aria-expanded={open}
          onClick={() => {
            setOpen(!open);
          }}
          className="text-xs font-medium text-accent underline-offset-4 hover:underline"
        >
          {open ? 'Show less' : 'Show more'}
        </button>
      ) : null}
    </div>
  );
}
