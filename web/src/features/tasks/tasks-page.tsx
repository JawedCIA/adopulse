import { Blocks, ExternalLink, X } from 'lucide-react';
import { useId } from 'react';
import { Link } from 'react-router';

import { PageHeader } from '@/app/page-header';
import { CollectionFilter, NotCollected, useCollectionFilter } from '@/components/collection-filter';
import { EmptyState } from '@/components/empty-state';
import { SortHeader } from '@/components/sort-header';
import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import { durationSince } from '@/features/agents/format';
import { isAdmin, useCurrentUser } from '@/features/auth/current-user';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { ErrorPanel, Loading, StaleBanner } from '@/features/ops/board-states';
import { sortRows, useTableSort } from '@/lib/table-sort';
import { useSearchValue } from '@/lib/use-search-value';

import { useTaskUsage, useTasks, type TaskPipeline, type TaskSummary, type TaskUsageRow } from './api';

const title = 'Tasks';
const summary = 'Which pipelines use which tasks, and at which versions.';

const TASK_COLUMNS = [
  { id: 'name', label: 'Task' },
  { id: 'pipelines', label: 'Pipelines' },
  { id: 'versions', label: 'Versions in use' },
  { id: 'lastSeen', label: 'Last seen' },
] as const;

/**
 * The tasks the pipelines use (F-085), for the connection chosen in the header: every task with how many pipelines
 * use it and at which major versions; choosing a task lists its pipelines, and choosing a pipeline lists its tasks.
 * Both choices are kept in the address (`?task=`, `?pipeline=`).
 */
export function TasksPage() {
  const user = useCurrentUser();
  const admin = isAdmin(user.data);
  const { connections, current } = useSelectedConnection();
  const collectionFilter = useCollectionFilter();
  const { collection } = collectionFilter;
  const [taskParam, setTask] = useSearchValue('task');
  const [pipelineParam, setPipeline] = useSearchValue('pipeline');
  const tasks = useTasks(current?.id, collection);

  return (
    <div className="mx-auto min-w-0 max-w-6xl">
      <PageHeader
        title={title}
        summary={summary}
        actions={<CollectionFilter filter={collectionFilter} resets={['task', 'pipeline']} />}
      />
      {render()}
    </div>
  );

  function render() {
    if (connections.isPending) {
      return <Loading label="Loading tasks" />;
    }
    if (connections.isError) {
      return (
        <ErrorPanel message="Connections could not be loaded." onRetry={() => void connections.refetch()} />
      );
    }
    if (current === undefined) {
      return (
        <EmptyState icon={Blocks} title="No Azure DevOps connection yet">
          {admin ? (
            <p>
              Tasks appear here once a connection is added.{' '}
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
    if (tasks.isPending) {
      return <Loading label="Loading tasks" />;
    }
    if (tasks.isError) {
      return <ErrorPanel message="Tasks could not be loaded." onRetry={() => void tasks.refetch()} />;
    }
    const data = tasks.data;
    const coverage = `From each pipeline's latest successful run in the last ${String(data.retentionDays)} days, or its latest failed run when none succeeded. Pipelines without a completed run in that time are not listed.`;
    if (data.tasks.length === 0) {
      const collected = data.freshness.some((freshness) => freshness.collectorState !== 'never');
      return (
        <div className="flex min-w-0 flex-col gap-6">
          <StaleBanner freshness={data.freshness} />
          {collected ? (
            <EmptyState icon={Blocks} title="No tasks found">
              <p>{`No pipeline has a completed run with tasks yet. ${coverage}`}</p>
            </EmptyState>
          ) : (
            <NotCollected icon={Blocks}>
              <p>
                The collector reads the tasks of each pipeline&apos;s latest run every 15 minutes, once the
                builds collector has stored its runs. They appear here after that.
              </p>
            </NotCollected>
          )}
        </div>
      );
    }
    const chosenTask = data.tasks.find((task) => task.taskId === taskParam);
    const chosenPipeline = data.pipelines.find((pipeline) => String(pipeline.definitionId) === pipelineParam);
    const several = collection === '' && collectionFilter.collections.length > 1;
    return (
      <div className="flex min-w-0 flex-col gap-6">
        <StaleBanner freshness={data.freshness} />
        <p className="text-sm text-muted-foreground">
          {`${String(data.tasks.length)} ${data.tasks.length === 1 ? 'task' : 'tasks'} in ${String(data.pipelineCount)} ${data.pipelineCount === 1 ? 'pipeline' : 'pipelines'}. ${coverage}`}
        </p>
        <PipelinePicker
          pipelines={data.pipelines}
          chosen={chosenPipeline}
          showCollection={several}
          onChoose={(pipeline) => {
            if (pipeline === undefined) {
              setPipeline('');
              return;
            }
            setPipeline(String(pipeline.definitionId), several ? { collection: pipeline.collection } : {});
          }}
        />
        {chosenPipeline === undefined ? null : (
          <UsagePanel
            connectionId={current.id}
            collection={collection}
            filter={{ definitionId: chosenPipeline.definitionId }}
            heading={`Tasks in ${chosenPipeline.pipelineName}`}
            by="task"
            onClear={() => {
              setPipeline('');
            }}
          />
        )}
        <TaskTable
          tasks={data.tasks}
          chosen={chosenTask?.taskId}
          onChoose={(task) => {
            setTask(chosenTask?.taskId === task.taskId ? '' : task.taskId);
          }}
        />
        {chosenTask === undefined ? null : (
          <UsagePanel
            connectionId={current.id}
            collection={collection}
            filter={{ taskId: chosenTask.taskId }}
            heading={`Pipelines using ${chosenTask.name}`}
            by="pipeline"
            onClear={() => {
              setTask('');
            }}
          />
        )}
      </div>
    );
  }
}

function PipelinePicker({
  pipelines,
  chosen,
  showCollection,
  onChoose,
}: {
  pipelines: TaskPipeline[];
  chosen: TaskPipeline | undefined;
  showCollection: boolean;
  onChoose: (pipeline: TaskPipeline | undefined) => void;
}) {
  const id = useId();
  const keyOf = (pipeline: TaskPipeline) => `${pipeline.collection}/${String(pipeline.definitionId)}`;
  return (
    <div className="flex flex-wrap items-center gap-3">
      <label htmlFor={id} className="text-sm font-medium">
        Pipeline
      </label>
      <select
        id={id}
        value={chosen === undefined ? '' : keyOf(chosen)}
        onChange={(event) => {
          onChoose(pipelines.find((pipeline) => keyOf(pipeline) === event.target.value));
        }}
        className="h-9 max-w-full rounded-md border border-control-border bg-transparent px-2 text-sm"
      >
        <option value="">Choose a pipeline to see its tasks</option>
        {pipelines.map((pipeline) => (
          <option key={keyOf(pipeline)} value={keyOf(pipeline)}>
            {`${pipeline.project} / ${pipeline.pipelineName}${showCollection ? ` (${pipeline.collection})` : ''}`}
          </option>
        ))}
      </select>
    </div>
  );
}

function versionsText(task: TaskSummary): string {
  return task.versions.map((version) => `v${version.major} (${String(version.pipelines)})`).join(', ');
}

function TaskTable({
  tasks,
  chosen,
  onChoose,
}: {
  tasks: TaskSummary[];
  chosen: string | undefined;
  onChoose: (task: TaskSummary) => void;
}) {
  const { sort, toggle, ariaSort } = useTableSort(
    'tasks',
    TASK_COLUMNS.map((column) => column.id),
  );
  const rows = sortRows(tasks, sort, (task, column) => {
    switch (column) {
      case 'pipelines':
        return task.pipelines;
      case 'versions':
        return task.versions.length;
      case 'lastSeen':
        return new Date(task.lastSeen);
      default:
        return task.name;
    }
  });
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="tasks-heading" className="flex min-w-0 flex-col gap-2 p-4">
        <h2 id="tasks-heading" className="text-lg font-semibold">
          All tasks
        </h2>
        <p className="text-xs text-muted-foreground">Choose a task to see the pipelines that use it.</p>
        <div className="min-w-0 overflow-x-auto">
          <table className="w-full text-left text-sm">
            <caption className="sr-only">Every task the pipelines use</caption>
            <thead>
              <tr className="border-b border-glass-border">
                {TASK_COLUMNS.map((column) => (
                  <SortHeader
                    key={column.id}
                    sorted={ariaSort(column.id)}
                    onToggle={() => {
                      toggle(column.id);
                    }}
                  >
                    {column.label}
                  </SortHeader>
                ))}
              </tr>
            </thead>
            <tbody>
              {rows.map((task) => (
                <tr
                  key={task.taskId}
                  className={`border-b border-glass-border last:border-0 ${chosen === task.taskId ? 'bg-accent/10' : ''}`}
                >
                  <th scope="row" className="px-3 py-2 font-medium">
                    <button
                      type="button"
                      aria-pressed={chosen === task.taskId}
                      onClick={() => {
                        onChoose(task);
                      }}
                      className="rounded text-left text-accent underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent"
                    >
                      {task.name}
                    </button>
                  </th>
                  <td className="px-3 py-2 tabular-nums">{task.pipelines}</td>
                  <td className="px-3 py-2">
                    {task.versions.length > 1 ? (
                      <span className="font-medium">{versionsText(task)}</span>
                    ) : (
                      versionsText(task)
                    )}
                  </td>
                  <td className="px-3 py-2 text-muted-foreground">{`${durationSince(task.lastSeen)} ago`}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>
    </GlassCard>
  );
}

function UsagePanel({
  connectionId,
  collection,
  filter,
  heading,
  by,
  onClear,
}: {
  connectionId: string;
  collection: string;
  filter: { taskId: string } | { definitionId: number };
  heading: string;
  /** What each row names: the pipeline (for a task) or the task (for a pipeline). */
  by: 'pipeline' | 'task';
  onClear: () => void;
}) {
  const headingId = useId();
  const usage = useTaskUsage(connectionId, collection, filter);
  const rows: TaskUsageRow[] = usage.data?.pages.flatMap((page) => page.rows) ?? [];
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby={headingId} className="flex min-w-0 flex-col gap-3 p-4">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h2 id={headingId} className="text-lg font-semibold">
            {heading}
          </h2>
          <Button size="sm" variant="outline" aria-label={`Close ${heading}`} onClick={onClear}>
            <X aria-hidden="true" className="size-3.5" />
            Close
          </Button>
        </div>
        {usage.isPending ? (
          <Loading label={`Loading ${heading.toLowerCase()}`} plain />
        ) : usage.isError ? (
          <ErrorPanel
            message={`${heading} could not be loaded.`}
            onRetry={() => void usage.refetch()}
            plain
          />
        ) : rows.length === 0 ? (
          <p className="text-sm text-muted-foreground">
            Nothing to list any more: the collector has moved on.
          </p>
        ) : (
          <>
            <div className="min-w-0 overflow-x-auto">
              <table className="w-full text-left text-sm">
                <caption className="sr-only">{heading}</caption>
                <thead>
                  <tr className="border-b border-glass-border">
                    {by === 'pipeline' ? (
                      <>
                        <th scope="col" className="px-3 py-2 font-medium">
                          Pipeline
                        </th>
                        <th scope="col" className="px-3 py-2 font-medium">
                          Project
                        </th>
                      </>
                    ) : (
                      <th scope="col" className="px-3 py-2 font-medium">
                        Task
                      </th>
                    )}
                    <th scope="col" className="px-3 py-2 font-medium">
                      Version
                    </th>
                    <th scope="col" className="px-3 py-2 font-medium">
                      Run read
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {rows.map((row) => (
                    <tr
                      key={`${row.collection}/${String(row.definitionId)}/${row.taskId}/${row.taskVersion}`}
                      className="border-b border-glass-border last:border-0"
                    >
                      {by === 'pipeline' ? (
                        <>
                          <th scope="row" className="px-3 py-2 font-medium">
                            {row.pipelineName}
                          </th>
                          <td className="px-3 py-2">{row.project}</td>
                        </>
                      ) : (
                        <th scope="row" className="px-3 py-2 font-medium">
                          {row.taskName}
                        </th>
                      )}
                      <td className="px-3 py-2 tabular-nums">{row.taskVersion}</td>
                      <td className="px-3 py-2">
                        <a
                          href={row.runUrl}
                          target="_blank"
                          rel="noopener noreferrer"
                          className="inline-flex items-center gap-1 text-accent underline-offset-4 hover:underline"
                        >
                          {row.buildNumber}
                          <ExternalLink aria-hidden="true" className="size-3.5 shrink-0" />
                          <span className="sr-only">(opens in Azure DevOps)</span>
                        </a>
                        <span className="ml-2 text-xs text-muted-foreground">{`${durationSince(row.finishTime)} ago`}</span>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {usage.hasNextPage ? (
              <Button
                size="sm"
                variant="outline"
                className="self-start"
                disabled={usage.isFetchingNextPage}
                onClick={() => void usage.fetchNextPage()}
              >
                {usage.isFetchingNextPage ? 'Loading…' : 'Load more'}
              </Button>
            ) : null}
          </>
        )}
      </section>
    </GlassCard>
  );
}
