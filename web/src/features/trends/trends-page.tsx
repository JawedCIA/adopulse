import {
  Activity,
  ChevronRight,
  CircleCheck,
  Clock,
  GitPullRequest,
  Rocket,
  ShieldAlert,
  TrendingUp,
} from 'lucide-react';
import { useMemo, useState, type ReactNode } from 'react';
import { Link } from 'react-router';

import { PageHeader } from '@/app/page-header';
import { CollectionFilter, NotCollected, useCollectionFilter } from '@/components/collection-filter';
import { EmptyState } from '@/components/empty-state';
import { SortHeader } from '@/components/sort-header';
import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import { isAdmin, useCurrentUser } from '@/features/auth/current-user';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { ErrorPanel, Loading, StaleBanner } from '@/features/ops/board-states';
import { ApiError } from '@/lib/api-client';
import { themeColor } from '@/lib/charts';
import { Chart, useThemeValues } from '@/lib/charts/chart';
import { sortRows, useTableSort } from '@/lib/table-sort';
import { useSearchValue } from '@/lib/use-search-value';
import { cn } from '@/lib/utils';

import {
  doraWindows,
  formatHours,
  formatRate,
  useDeploymentPipelines,
  useDora,
  useSaveDeploymentPipelines,
  useTrends,
  type DeploymentPipelines,
  type DoraResponse,
  type DoraWindow,
  type TrendWeek,
} from './api';
import { weeklyChartOptions } from './weekly-chart-options';

const title = 'Trends';
const summary = 'DORA metrics and weekly trends of delivery.';
const windowLabel: Record<DoraWindow, string> = { '30d': 'Last 30 days', '90d': 'Last 90 days' };
const one = new Intl.NumberFormat('en', { maximumFractionDigits: 1 });

/**
 * Trends and DORA metrics (F-060) for the connection chosen in the header: deployment frequency, change failure
 * rate, time to restore, and pull request cycle time, each with its change from the previous window; weekly charts
 * with table views; and, for Admins, the pipelines that count as deployments. The window and project are kept in the address.
 */
export function TrendsPage() {
  const user = useCurrentUser();
  const admin = isAdmin(user.data);
  const { connections, current } = useSelectedConnection();
  const collectionFilter = useCollectionFilter();
  const [windowValue, setWindow] = useSearchValue('window');
  const [project, setProject] = useSearchValue('project');
  const window: DoraWindow = (doraWindows as readonly string[]).includes(windowValue)
    ? (windowValue as DoraWindow)
    : '30d';
  const dora = useDora(current?.id, window, project, collectionFilter.collection);
  const trends = useTrends(current?.id, project, collectionFilter.collection);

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
      return <Loading label="Loading trends" />;
    }
    if (connections.isError) {
      return (
        <ErrorPanel message="Connections could not be loaded." onRetry={() => void connections.refetch()} />
      );
    }
    if (current === undefined) {
      return (
        <EmptyState icon={TrendingUp} title="No Azure DevOps connection yet">
          {admin ? (
            <p>
              Trends appear here once a connection is added.{' '}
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
    if (dora.isPending) {
      return <Loading label="Loading trends" />;
    }
    if (dora.isError) {
      return <ErrorPanel message="Trends could not be loaded." onRetry={() => void dora.refetch()} />;
    }
    const data = dora.data;
    const projects =
      project !== '' && !data.projects.includes(project) ? [...data.projects, project] : data.projects;
    return (
      <div className="flex min-w-0 flex-col gap-6">
        <StaleBanner freshness={data.freshness} />
        {data.freshness.every((freshness) => freshness.asOf === null) ? (
          <NotCollected icon={TrendingUp}>
            <p>
              The collector reads finished pipeline runs every minute. Trends appear here after its first run.
            </p>
          </NotCollected>
        ) : (
          <>
            <div className="flex flex-wrap items-center gap-4">
              <div
                role="group"
                aria-label="Time window"
                className="inline-flex rounded-md border border-control-border p-0.5"
              >
                {doraWindows.map((option) => (
                  <button
                    key={option}
                    type="button"
                    aria-pressed={option === window}
                    onClick={() => {
                      setWindow(option === '30d' ? '' : option);
                    }}
                    className={cn(
                      'rounded px-3 py-1 text-sm',
                      option === window
                        ? 'bg-accent text-on-accent'
                        : 'text-muted-foreground hover:text-foreground',
                    )}
                  >
                    {windowLabel[option]}
                  </button>
                ))}
              </div>
              <label className="flex items-center gap-2 text-sm">
                <span>Project</span>
                <select
                  value={project}
                  onChange={(event) => {
                    setProject(event.target.value);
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
            </div>
            <DoraTiles data={data} admin={admin} />
            {trends.data === undefined ? (
              trends.isError ? (
                <ErrorPanel
                  message="Weekly trends could not be loaded."
                  onRetry={() => void trends.refetch()}
                />
              ) : (
                <Loading label="Loading weekly trends" />
              )
            ) : (
              <WeeklyCards weeks={trends.data.weeks} />
            )}
            {admin ? <PipelinePicker connectionId={current.id} /> : null}
          </>
        )}
      </div>
    );
  }
}

/** The change from the previous window, in words. */
function change(now: number | null, before: number | null, format: (value: number) => string): string {
  if (now === null || before === null) {
    return 'no earlier figure';
  }
  if (Math.abs(now - before) < 1e-9) {
    return 'same as before';
  }
  return `${now > before ? 'up' : 'down'} from ${format(before)}`;
}

function DoraTiles({ data, admin }: { data: DoraResponse; admin: boolean }) {
  const { current, previous } = data;
  const perWeek = (value: number) => `${one.format(value)} per week`;
  const failures =
    current.changeFailureRate === null ? 0 : Math.round(current.changeFailureRate * current.finishedRuns);
  const ready = data.status === 'ready';
  return (
    <section aria-label="DORA metrics" className="flex flex-col gap-3">
      {ready ? (
        <p className="text-sm text-muted-foreground">{`Deployments are runs of: ${data.pipelines.join(', ') || 'the marked pipelines'}.`}</p>
      ) : (
        <p className="text-sm text-muted-foreground">
          {admin
            ? 'Choose which pipelines are deployments to see these figures.'
            : 'Ask an administrator to mark which pipelines are deployments.'}
        </p>
      )}
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <Tile
          label="Deployment frequency"
          value={ready && current.deploymentsPerWeek !== null ? perWeek(current.deploymentsPerWeek) : '–'}
          note={
            ready
              ? `${String(current.deployments)} deployments · ${change(current.deploymentsPerWeek, previous.deploymentsPerWeek, perWeek)}`
              : 'not set up'
          }
          icon={<Rocket aria-hidden="true" className="size-5 text-accent" />}
        />
        <Tile
          label="Change failure rate"
          value={ready ? formatRate(current.changeFailureRate) : '–'}
          note={
            ready
              ? `${String(failures)} of ${String(current.finishedRuns)} runs failed · ${change(current.changeFailureRate, previous.changeFailureRate, (value) => formatRate(value))}`
              : 'not set up'
          }
          icon={
            <ShieldAlert
              aria-hidden="true"
              className={cn('size-5', failures > 0 ? 'text-failure' : 'text-muted-foreground')}
            />
          }
        />
        <Tile
          label="Time to restore"
          value={ready ? formatHours(current.timeToRestoreHours) : '–'}
          note={
            ready
              ? `${current.notRestored > 0 ? `${String(current.notRestored)} not restored yet` : 'all restored'} · ${change(current.timeToRestoreHours, previous.timeToRestoreHours, (value) => formatHours(value))}`
              : 'not set up'
          }
          icon={<Clock aria-hidden="true" className="size-5 text-muted-foreground" />}
        />
        <Tile
          label="Pull request cycle time"
          value={formatHours(current.pullRequestCycleTimeHours)}
          note={`median, creation to completion · ${change(current.pullRequestCycleTimeHours, previous.pullRequestCycleTimeHours, (value) => formatHours(value))}`}
          icon={<GitPullRequest aria-hidden="true" className="size-5 text-muted-foreground" />}
        />
      </div>
    </section>
  );
}

function Tile({ label, value, icon, note }: { label: string; value: string; icon: ReactNode; note: string }) {
  return (
    <GlassCard>
      <div role="group" aria-label={label} className="flex flex-col gap-1 p-4">
        <p className="flex items-center justify-between gap-2 text-sm text-muted-foreground">
          {label}
          {icon}
        </p>
        <p className="text-2xl font-semibold tabular-nums">{value}</p>
        <p className="text-xs text-muted-foreground">{note}</p>
      </div>
    </GlassCard>
  );
}

type Measure = {
  /** The key of its table's sort in the address (F-080). */
  sortKey: string;
  title: string;
  kind: 'bar' | 'line';
  value: (week: TrendWeek) => number | null;
  format: (value: number | null) => string;
};

const count = (value: number | null) => (value === null ? '–' : one.format(value));

const measures: Measure[] = [
  { sortKey: 'runs', title: 'Pipeline runs', kind: 'bar', value: (week) => week.runs, format: count },
  {
    sortKey: 'run-success',
    title: 'Run success rate',
    kind: 'line',
    value: (week) => week.runSuccessRate,
    format: formatRate,
  },
  {
    sortKey: 'deployments',
    title: 'Deployments',
    kind: 'bar',
    value: (week) => week.deployments,
    format: count,
  },
  {
    sortKey: 'test-pass',
    title: 'Test pass rate',
    kind: 'line',
    value: (week) => week.testPassRate,
    format: formatRate,
  },
  {
    sortKey: 'prs-completed',
    title: 'Pull requests completed',
    kind: 'bar',
    value: (week) => week.pullRequestsCompleted,
    format: count,
  },
  {
    sortKey: 'pr-cycle',
    title: 'Pull request cycle time',
    kind: 'line',
    value: (week) => week.pullRequestCycleTimeHours,
    format: formatHours,
  },
];

function WeeklyCards({ weeks }: { weeks: TrendWeek[] }) {
  return (
    <div className="grid min-w-0 grid-cols-1 gap-4 lg:grid-cols-2">
      {measures.map((measure) => (
        <WeeklyCard key={measure.title} measure={measure} weeks={weeks} />
      ))}
    </div>
  );
}

function WeeklyCard({ measure, weeks }: { measure: Measure; weeks: TrendWeek[] }) {
  const [asTable, setAsTable] = useState(false);
  const colors = useThemeValues(() => ({
    series: themeColor('--app-chart-2', '#4c58d9'),
    text: themeColor('--ap-fg', '#14142b'),
    muted: themeColor('--app-muted-fg', '#5c5c76'),
    grid: themeColor('--app-glass-border', '#d9d9e3'),
    surface: themeColor('--ap-surface', '#ffffff'),
  }));
  const starts = weeks.map((week) => week.start);
  const values = weeks.map(measure.value);
  const options = useMemo(
    () => weeklyChartOptions(starts, values, measure.kind, measure.format, colors),
    // The series change only with the weeks.
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [weeks, measure, colors],
  );
  const { sort, toggle, ariaSort } = useTableSort(measure.sortKey, ['week', 'value']);
  const rows = sortRows(
    weeks.map((week, index) => ({ start: week.start, value: values[index] ?? null })),
    sort,
    (row, column) => (column === 'value' ? row.value : row.start),
  );
  return (
    <GlassCard className="min-w-0">
      <section aria-label={measure.title} className="flex min-w-0 flex-col gap-3 p-5">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 className="text-base font-semibold">{measure.title}</h2>
          <Button
            variant="outline"
            size="sm"
            onClick={() => {
              setAsTable(!asTable);
            }}
          >
            {asTable ? 'Show as chart' : 'Show as table'}
          </Button>
        </div>
        {asTable ? (
          <table className="w-full text-left text-sm">
            <caption className="sr-only">{`${measure.title} per week`}</caption>
            <thead>
              <tr className="border-b border-glass-border">
                <SortHeader
                  sorted={ariaSort('week')}
                  onToggle={() => {
                    toggle('week');
                  }}
                >
                  Week of
                </SortHeader>
                <SortHeader
                  sorted={ariaSort('value')}
                  onToggle={() => {
                    toggle('value');
                  }}
                >
                  {measure.title}
                </SortHeader>
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => (
                <tr key={row.start} className="border-b border-glass-border last:border-0">
                  <th scope="row" className="px-3 py-1.5 font-normal">
                    {row.start}
                  </th>
                  <td className="px-3 py-1.5 tabular-nums">{measure.format(row.value)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        ) : (
          <Chart options={options} label={`${measure.title} per week`} height={180} />
        )}
      </section>
    </GlassCard>
  );
}

function PipelinePicker({ connectionId }: { connectionId: string }) {
  const list = useDeploymentPipelines(connectionId, true);
  return (
    <GlassCard className="min-w-0">
      <section aria-label="Deployment pipelines" className="flex min-w-0 flex-col gap-3 p-6">
        <h2 className="text-lg font-semibold">Deployment pipelines</h2>
        <p className="text-sm text-muted-foreground">
          Runs of the pipelines you tick count as deployments for the DORA figures. Only administrators see
          this.
        </p>
        {list.isPending ? (
          <Loading label="Loading pipelines" />
        ) : list.isError ? (
          <ErrorPanel message="The pipelines could not be loaded." onRetry={() => void list.refetch()} />
        ) : list.data.pipelines.length === 0 ? (
          <p className="text-sm text-muted-foreground">No pipeline has finished a run yet.</p>
        ) : (
          <PipelineForm key={list.data.version} connectionId={connectionId} data={list.data} />
        )}
      </section>
    </GlassCard>
  );
}

function PipelineForm({ connectionId, data }: { connectionId: string; data: DeploymentPipelines }) {
  const key = (pipeline: { collection: string; project: string; definitionId: number }) =>
    `${pipeline.collection}/${pipeline.project}/${String(pipeline.definitionId)}`;
  const [chosen, setChosen] = useState(
    () => new Set(data.pipelines.filter((pipeline) => pipeline.marked).map(key)),
  );
  const [open, setOpen] = useState(() => new Set<string>());
  const [find, setFind] = useState('');
  const save = useSaveDeploymentPipelines(connectionId);
  const conflict = save.error instanceof ApiError && save.error.status === 409;

  // Projects in order, each with its pipelines; a search keeps the projects or pipelines whose names match.
  const needle = find.trim().toLowerCase();
  const byProject = new Map<string, DeploymentPipelines['pipelines']>();
  for (const pipeline of data.pipelines) {
    byProject.set(pipeline.project, [...(byProject.get(pipeline.project) ?? []), pipeline]);
  }
  const shown = [...byProject.entries()]
    .map(([project, items]) => {
      const projectMatches = project.toLowerCase().includes(needle);
      return [
        project,
        projectMatches ? items : items.filter((pipeline) => pipeline.name.toLowerCase().includes(needle)),
      ] as const;
    })
    .filter(([, items]) => items.length > 0);

  function setAll(items: DeploymentPipelines['pipelines'], marked: boolean) {
    const next = new Set(chosen);
    for (const pipeline of items) {
      if (marked) {
        next.add(key(pipeline));
      } else {
        next.delete(key(pipeline));
      }
    }
    setChosen(next);
  }

  return (
    <form
      onSubmit={(event) => {
        event.preventDefault();
        save.mutate({
          version: data.version,
          pipelines: data.pipelines
            .filter((pipeline) => chosen.has(key(pipeline)))
            .map(({ collection, project, definitionId }) => ({ collection, project, definitionId })),
        });
      }}
      className="flex flex-col gap-4"
    >
      <div className="flex flex-wrap items-end gap-3">
        <label className="flex flex-col gap-1 text-sm">
          <span>Find a project or pipeline</span>
          <input
            value={find}
            onChange={(event) => {
              setFind(event.target.value);
            }}
            className="h-9 w-72 rounded-md border border-control-border bg-surface px-2 text-sm"
          />
        </label>
        <Button
          type="button"
          variant="outline"
          size="sm"
          onClick={() => {
            setOpen(new Set(shown.map(([project]) => project)));
          }}
        >
          Expand all
        </Button>
        <Button
          type="button"
          variant="outline"
          size="sm"
          onClick={() => {
            setOpen(new Set());
          }}
        >
          Collapse all
        </Button>
        <span className="text-sm text-muted-foreground">{`${String(chosen.size)} of ${String(data.pipelines.length)} pipelines marked`}</span>
      </div>
      {shown.length === 0 ? (
        <p className="text-sm text-muted-foreground">{`Nothing matches ${find}.`}</p>
      ) : null}
      <div className="grid min-w-0 grid-cols-1 items-start gap-3 md:grid-cols-2 xl:grid-cols-3">
        {shown.map(([project, items]) => {
          const all = byProject.get(project) ?? [];
          const marked = all.filter((pipeline) => chosen.has(key(pipeline))).length;
          // A search opens every project it matches.
          const expanded = needle !== '' || open.has(project);
          const panel = `pipelines-${project.replace(/[^A-Za-z0-9]/g, '-')}`;
          return (
            <div key={project} className="min-w-0 rounded-md border border-glass-border">
              <button
                type="button"
                aria-expanded={expanded}
                aria-controls={panel}
                onClick={() => {
                  const next = new Set(open);
                  if (next.has(project)) {
                    next.delete(project);
                  } else {
                    next.add(project);
                  }
                  setOpen(next);
                }}
                className="flex w-full items-center gap-2 px-3 py-2 text-left text-sm"
              >
                <ChevronRight
                  aria-hidden="true"
                  className={cn('size-3.5 shrink-0 transition-transform', expanded && 'rotate-90')}
                />
                <span className="min-w-0 flex-1 truncate font-medium">{project}</span>
                <span
                  className={cn(
                    'whitespace-nowrap text-xs',
                    marked > 0 ? 'text-accent' : 'text-muted-foreground',
                  )}
                >
                  {`${String(marked)} of ${String(all.length)} marked`}
                </span>
              </button>
              {expanded ? (
                <div id={panel} className="flex flex-col gap-2 border-t border-glass-border px-3 py-2">
                  <div className="flex gap-2">
                    <Button
                      type="button"
                      variant="outline"
                      size="sm"
                      aria-label={`Mark all in ${project}`}
                      onClick={() => {
                        setAll(all, true);
                      }}
                    >
                      Mark all
                    </Button>
                    <Button
                      type="button"
                      variant="outline"
                      size="sm"
                      aria-label={`Clear ${project}`}
                      onClick={() => {
                        setAll(all, false);
                      }}
                    >
                      Clear
                    </Button>
                  </div>
                  <div className="grid grid-cols-1 gap-x-4 gap-y-1.5 sm:grid-cols-2">
                    {items.map((pipeline) => (
                      <label key={key(pipeline)} className="flex min-w-0 items-center gap-2 text-sm">
                        <input
                          type="checkbox"
                          checked={chosen.has(key(pipeline))}
                          onChange={(event) => {
                            const next = new Set(chosen);
                            if (event.target.checked) {
                              next.add(key(pipeline));
                            } else {
                              next.delete(key(pipeline));
                            }
                            setChosen(next);
                          }}
                          className="size-4 shrink-0 accent-(--ap-accent)"
                        />
                        <span className="truncate" title={pipeline.name}>
                          {pipeline.name}
                        </span>
                      </label>
                    ))}
                  </div>
                </div>
              ) : null}
            </div>
          );
        })}
      </div>
      <div className="flex flex-wrap items-center gap-3">
        <Button type="submit" size="sm" disabled={save.isPending}>
          Save
        </Button>
        {save.isSuccess ? (
          <span className="inline-flex items-center gap-1 text-sm text-success">
            <CircleCheck aria-hidden="true" className="size-4" />
            Saved.
          </span>
        ) : null}
        {conflict ? (
          <span role="alert" className="inline-flex items-center gap-1 text-sm">
            <Activity aria-hidden="true" className="size-4 text-warning" />
            The pipelines were changed by someone else since you loaded them. Reload the page to see the
            change.
          </span>
        ) : save.isError ? (
          <span role="alert" className="text-sm">
            The pipelines could not be saved. Try again.
          </span>
        ) : null}
      </div>
    </form>
  );
}
