import {
  flexRender,
  getCoreRowModel,
  getSortedRowModel,
  useReactTable,
  type ColumnDef,
} from '@tanstack/react-table';
import { CircleCheck, CircleX, Database, FlaskConical, Shuffle, TriangleAlert } from 'lucide-react';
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
import { SortHeader } from '@/components/sort-header';
import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import { isAdmin, useCurrentUser } from '@/features/auth/current-user';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { ErrorPanel, Loading, StaleBanner } from '@/features/ops/board-states';
import { themeColor } from '@/lib/charts';
import { Chart, useThemeValues } from '@/lib/charts/chart';
import { sortRows, useTableSort, useTableSorting } from '@/lib/table-sort';
import { useSearchValue } from '@/lib/use-search-value';
import { cn } from '@/lib/utils';

import {
  testWindows,
  useTests,
  type FlakyTest,
  type PipelineTests,
  type TestWindow,
  type TestsResponse,
} from './api';
import { trendChartOptions } from './trend-chart-options';

const title = 'Tests';
const summary = 'Test results across pipelines.';

const windowLabel: Record<TestWindow, string> = { '7d': 'Last 7 days', '30d': 'Last 30 days' };
const percent = new Intl.NumberFormat(undefined, { style: 'percent', maximumFractionDigits: 1 });
const number = new Intl.NumberFormat();

/** At or above this pass rate a pipeline counts as healthy; below the lower one, as failing. */
const HEALTHY = 0.95;
const FAILING = 0.8;

function rateTone(rate: number | null): string | undefined {
  if (rate === null) {
    return undefined;
  }
  return rate >= HEALTHY ? 'text-success' : rate >= FAILING ? 'text-warning' : 'text-failure';
}

const formatRate = (rate: number | null) => (rate === null ? '—' : percent.format(rate));

/**
 * Test pass rates and flaky tests (F-042) for the connection chosen in the header: the window's pass rate, a
 * daily trend with a table view, pipelines worst first, and flaky tests where Analytics is available. The window
 * and the project and pipeline filters are kept in the address.
 */
export function TestsPage() {
  const user = useCurrentUser();
  const { connections, current } = useSelectedConnection();
  const collectionFilter = useCollectionFilter();
  const [windowValue, setWindow] = useSearchValue('window');
  const [project, setProject] = useSearchValue('project');
  const [definitionValue, setDefinition] = useSearchValue('definition');
  // Only values the endpoint accepts reach it: anything else in the address falls back to the default.
  const window: TestWindow = (testWindows as readonly string[]).includes(windowValue)
    ? (windowValue as TestWindow)
    : '7d';
  const definition = /^\d+$/.test(definitionValue) ? definitionValue : '';
  const tests = useTests(current?.id, { window, project, definition }, collectionFilter.collection);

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
      return <Loading label="Loading tests" />;
    }
    if (connections.isError) {
      return (
        <ErrorPanel message="Connections could not be loaded." onRetry={() => void connections.refetch()} />
      );
    }
    if (current === undefined) {
      return (
        <EmptyState icon={FlaskConical} title="No Azure DevOps connection yet">
          {isAdmin(user.data) ? (
            <p>
              Test results appear here once a connection is added.{' '}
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
    if (tests.isPending) {
      return <Loading label="Loading tests" />;
    }
    if (tests.isError) {
      return <ErrorPanel message="Test results could not be loaded." onRetry={() => void tests.refetch()} />;
    }
    return (
      <Board
        data={tests.data}
        window={window}
        project={project}
        definition={definition}
        onWindow={(next) => {
          setWindow(next === '7d' ? '' : next);
        }}
        onProject={(next) => {
          // A pipeline belongs to one project: a new project clears the pipeline, in the same navigation.
          setProject(next, { definition: '' });
        }}
        onDefinition={setDefinition}
      />
    );
  }
}

type BoardProps = {
  data: TestsResponse;
  window: TestWindow;
  project: string;
  definition: string;
  onWindow: (window: TestWindow) => void;
  onProject: (project: string) => void;
  onDefinition: (definition: string) => void;
};

function Board({ data, window, project, definition, onWindow, onProject, onDefinition }: BoardProps) {
  const neverCollected = data.freshness.every((freshness) => freshness.asOf === null);
  const projects =
    project !== '' && !data.projects.includes(project) ? [...data.projects, project] : data.projects;
  const pipelines = data.pipelineChoices.filter(
    (pipeline) =>
      project === '' || pipeline.project.localeCompare(project, undefined, { sensitivity: 'base' }) === 0,
  );

  return (
    <div className="flex min-w-0 flex-col gap-6">
      <StaleBanner freshness={data.freshness} />
      {neverCollected ? (
        <NotCollected icon={FlaskConical}>
          <p>
            The collector reads this connection&apos;s test runs every 5 minutes. Test results appear here
            after its first run.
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
          {data.summary.runs === 0 ? (
            <EmptyState icon={FlaskConical} title="No test runs">
              <p>{`No automated test runs finished in the ${windowLabel[window].toLowerCase()}.`}</p>
            </EmptyState>
          ) : (
            <>
              <SummaryTiles data={data} />
              <TrendCard data={data} window={window} />
              <PipelinesCard pipelines={data.pipelines} />
            </>
          )}
          <FlakyCard data={data} window={window} />
        </>
      )}
    </div>
  );
}

function WindowSwitch({ value, onChange }: { value: TestWindow; onChange: (window: TestWindow) => void }) {
  return (
    <div
      role="group"
      aria-label="Time window"
      className="inline-flex rounded-md border border-control-border p-0.5"
    >
      {testWindows.map((option) => (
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

function SummaryTiles({ data }: { data: TestsResponse }) {
  const { summary: totals, flaky } = data;
  const rate = totals.passRate;
  return (
    <section aria-label="Summary" className="grid grid-cols-2 gap-4 lg:grid-cols-4">
      <Tile
        label="Pass rate"
        value={formatRate(rate)}
        tone={rateTone(rate)}
        icon={
          rate !== null && rate >= HEALTHY ? (
            <CircleCheck aria-hidden="true" className="size-5 text-success" />
          ) : (
            <TriangleAlert
              aria-hidden="true"
              className={cn('size-5', rateTone(rate) ?? 'text-muted-foreground')}
            />
          )
        }
      />
      <Tile
        label="Test runs"
        value={number.format(totals.runs)}
        icon={<FlaskConical aria-hidden="true" className="size-5 text-muted-foreground" />}
      />
      <Tile
        label="Failed tests"
        value={number.format(totals.failed)}
        tone={totals.failed > 0 ? 'text-failure' : undefined}
        icon={
          <CircleX
            aria-hidden="true"
            className={cn('size-5', totals.failed > 0 ? 'text-failure' : 'text-muted-foreground')}
          />
        }
      />
      <Tile
        label="Flaky tests"
        value={flaky.available ? number.format(flaky.count) : '—'}
        tone={flaky.count > 0 ? 'text-warning' : undefined}
        icon={
          <Shuffle
            aria-hidden="true"
            className={cn(
              'size-5',
              flaky.count > 0 ? 'text-warning motion-safe:animate-pulse' : 'text-muted-foreground',
            )}
          />
        }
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

function TrendCard({ data, window }: { data: TestsResponse; window: TestWindow }) {
  const [asTable, setAsTable] = useState(false);
  const colors = useThemeValues(() => ({
    line: themeColor('--app-chart-1', '#00876a'),
    text: themeColor('--ap-fg', '#14142b'),
    muted: themeColor('--app-muted-fg', '#5c5c76'),
    grid: themeColor('--app-glass-border', '#d9d9e3'),
    surface: themeColor('--ap-surface', '#ffffff'),
  }));
  const options = useMemo(() => trendChartOptions(data.trend, colors), [data.trend, colors]);
  const days = data.trend.filter((point) => point.passRate !== null);
  const { sort, toggle, ariaSort } = useTableSort('trend', ['date', 'runs', 'passRate']);
  const trend = sortRows(data.trend, sort, (point, column) =>
    column === 'runs' ? point.runs : column === 'passRate' ? point.passRate : point.date,
  );
  const label = `Daily test pass rate for the ${windowLabel[window].toLowerCase()}: ${String(days.length)} days with test runs, overall ${formatRate(data.summary.passRate)}`;
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="pass-rate-trend" className="flex min-w-0 flex-col gap-4 p-6">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 id="pass-rate-trend" className="text-lg font-semibold">
            Pass rate by day
          </h2>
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
          <div className="min-w-0 overflow-x-auto">
            <table className="w-full text-left text-sm">
              <caption className="sr-only">Pass rate by day</caption>
              <thead>
                <tr className="border-b border-glass-border">
                  {(
                    [
                      ['date', 'Day'],
                      ['runs', 'Runs'],
                      ['passRate', 'Pass rate'],
                    ] as const
                  ).map(([id, heading]) => (
                    <SortHeader
                      key={id}
                      sorted={ariaSort(id)}
                      onToggle={() => {
                        toggle(id);
                      }}
                    >
                      {heading}
                    </SortHeader>
                  ))}
                </tr>
              </thead>
              <tbody>
                {trend.map((point) => (
                  <tr key={point.date} className="border-b border-glass-border last:border-0">
                    <th scope="row" className="px-3 py-1.5 font-normal">
                      {point.date}
                    </th>
                    <td className="px-3 py-1.5 tabular-nums">{number.format(point.runs)}</td>
                    <td className={cn('px-3 py-1.5 tabular-nums', rateTone(point.passRate))}>
                      {formatRate(point.passRate)}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : (
          <Chart options={options} label={label} height={240} />
        )}
      </section>
    </GlassCard>
  );
}

const pipelineColumns: ColumnDef<PipelineTests>[] = [
  {
    id: 'pipeline',
    accessorFn: (item) => item.pipelineName,
    header: 'Pipeline',
    cell: ({ row }) => (
      <span className="flex min-w-0 flex-col">
        <span className="font-medium">{row.original.pipelineName}</span>
        <span className="text-muted-foreground">{row.original.project}</span>
      </span>
    ),
  },
  {
    id: 'runs',
    accessorFn: (item) => item.runs,
    header: 'Runs',
    cell: ({ row }) => number.format(row.original.runs),
  },
  {
    id: 'failed',
    accessorFn: (item) => item.failed,
    header: 'Failed tests',
    cell: ({ row }) => number.format(row.original.failed),
  },
  {
    id: 'rate',
    accessorFn: (item) => item.passRate,
    header: 'Pass rate',
    cell: ({ row }) => (
      <span className="flex min-w-32 flex-col gap-1">
        <span className={cn('tabular-nums', rateTone(row.original.passRate))}>
          {formatRate(row.original.passRate)}
        </span>
        <span aria-hidden="true" className="block h-1.5 w-full overflow-hidden rounded-full bg-glass-border">
          <span
            className={cn(
              'block h-full rounded-full',
              (row.original.passRate ?? 0) >= HEALTHY
                ? 'bg-success'
                : (row.original.passRate ?? 0) >= FAILING
                  ? 'bg-warning'
                  : 'bg-failure',
            )}
            style={{ width: `${String(Math.round((row.original.passRate ?? 0) * 100))}%` }}
          />
        </span>
      </span>
    ),
  },
  { id: 'collection', accessorKey: 'collection', header: 'Collection' },
];

function PipelinesCard({ pipelines }: { pipelines: PipelineTests[] }) {
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="pipelines-worst-first" className="flex min-w-0 flex-col gap-4 p-6">
        <h2 id="pipelines-worst-first" className="text-lg font-semibold">
          Pipelines, worst first
        </h2>
        <DataTable
          sortKey="test-pipelines"
          rows={pipelines}
          columns={pipelineColumns}
          caption="Pipelines by test pass rate, worst first"
          rowId={(item) => `${item.collection}/${String(item.definitionId)}`}
        />
      </section>
    </GlassCard>
  );
}

const flakyColumns: ColumnDef<FlakyTest>[] = [
  {
    id: 'test',
    accessorFn: (item) => item.testName,
    header: 'Test',
    cell: ({ row }) => (
      <span className="flex min-w-0 flex-col">
        <span className="inline-flex items-center gap-1.5 font-medium">
          <Shuffle aria-hidden="true" className="size-3.5 shrink-0 text-warning" />
          <span className="break-all">{row.original.testName}</span>
        </span>
        <span className="break-all text-muted-foreground">{row.original.containerName}</span>
      </span>
    ),
  },
  {
    id: 'pipeline',
    accessorFn: (item) => item.pipelineName,
    header: 'Pipeline',
    cell: ({ row }) => (
      <span className="flex flex-col">
        <span>{row.original.pipelineName}</span>
        <span className="text-muted-foreground">{row.original.project}</span>
      </span>
    ),
  },
  {
    id: 'passed',
    accessorFn: (item) => item.passed,
    header: 'Passed',
    cell: ({ row }) => number.format(row.original.passed),
  },
  {
    id: 'failed',
    accessorFn: (item) => item.failed,
    header: 'Failed',
    cell: ({ row }) => number.format(row.original.failed),
  },
  {
    id: 'flakiness',
    accessorFn: (item) => item.flakiness,
    header: 'Fails',
    cell: ({ row }) => (
      <span className="tabular-nums">{`${percent.format(row.original.flakiness)} of runs`}</span>
    ),
  },
  { id: 'collection', accessorKey: 'collection', header: 'Collection' },
];

function FlakyCard({ data, window }: { data: TestsResponse; window: TestWindow }) {
  const { flaky } = data;
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="flaky-tests" className="flex min-w-0 flex-col gap-4 p-6">
        <h2 id="flaky-tests" className="flex items-center gap-2 text-lg font-semibold">
          <Shuffle aria-hidden="true" className="size-5 text-warning" />
          {flaky.available ? `Flaky tests (${number.format(flaky.count)})` : 'Flaky tests'}
        </h2>
        {!flaky.available ? (
          <p className="flex items-start gap-2 text-sm text-muted-foreground">
            <Database aria-hidden="true" className="mt-0.5 size-4 shrink-0" />
            Flaky tests need Analytics. Test connection did not find Analytics on this server, so only pass
            rates are shown.
          </p>
        ) : flaky.tests.length === 0 ? (
          <p className="flex items-center gap-2 text-sm text-muted-foreground">
            <CircleCheck aria-hidden="true" className="size-4 text-success" />
            {`No test both passed and failed on a pipeline in the ${windowLabel[window].toLowerCase()}.`}
          </p>
        ) : (
          <>
            <p className="text-sm text-muted-foreground">
              Tests that both passed and failed on the same pipeline, most failures first.
            </p>
            <DataTable
              sortKey="flaky"
              rows={flaky.tests}
              columns={flakyColumns}
              caption="Flaky tests, most failures first"
              rowId={(item) =>
                `${item.collection}/${item.project}/${item.pipelineName}/${item.containerName}/${item.testName}`
              }
            />
            {flaky.count > flaky.tests.length ? (
              <p className="text-sm text-muted-foreground">{`Showing ${number.format(flaky.tests.length)} of ${number.format(flaky.count)}.`}</p>
            ) : null}
          </>
        )}
      </section>
    </GlassCard>
  );
}

function DataTable<T>({
  sortKey,
  rows,
  columns,
  caption,
  rowId,
}: {
  /** The table's key for its sort in the address (F-080). */
  sortKey: string;
  rows: T[];
  columns: ColumnDef<T>[];
  caption: string;
  rowId: (row: T) => string;
}) {
  // The Collection column only when the page shows several collections (F-077).
  const showCollection = useShowCollectionColumn();
  const { toggle, ariaSort, sorting, defaultColumn } = useTableSorting(
    sortKey,
    columns.flatMap((column) => (column.id === undefined ? [] : [column.id])),
  );
  // TanStack Table 8 returns functions React's compiler cannot memoize; the app does not use the compiler.
  // eslint-disable-next-line react-hooks/incompatible-library
  const table = useReactTable({
    data: rows,
    columns,
    state: { sorting, columnVisibility: { collection: showCollection } },
    defaultColumn,
    getCoreRowModel: getCoreRowModel(),
    getSortedRowModel: getSortedRowModel(),
    getRowId: rowId,
  });
  return (
    <div className="min-w-0 overflow-x-auto">
      <table className="w-full text-left text-sm">
        <caption className="sr-only">{caption}</caption>
        <thead>
          {table.getHeaderGroups().map((group) => (
            <tr key={group.id} className="border-b border-glass-border">
              {group.headers.map((header) =>
                header.column.getCanSort() ? (
                  <SortHeader
                    key={header.id}
                    sorted={ariaSort(header.column.id)}
                    onToggle={() => {
                      toggle(header.column.id);
                    }}
                    className="whitespace-nowrap"
                  >
                    {flexRender(header.column.columnDef.header, header.getContext())}
                  </SortHeader>
                ) : (
                  <th
                    key={header.id}
                    scope="col"
                    className="whitespace-nowrap px-3 py-2 font-medium text-muted-foreground"
                  >
                    {flexRender(header.column.columnDef.header, header.getContext())}
                  </th>
                ),
              )}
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
  );
}
