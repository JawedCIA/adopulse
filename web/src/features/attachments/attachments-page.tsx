import {
  flexRender,
  getCoreRowModel,
  getSortedRowModel,
  useReactTable,
  type ColumnDef,
} from '@tanstack/react-table';
import {
  ExternalLink,
  FileCheck2,
  HardDrive,
  Paperclip,
  ShieldAlert,
  ShieldCheck,
  TriangleAlert,
} from 'lucide-react';
import { useMemo, useState, type ReactNode } from 'react';
import { Link } from 'react-router';

import { PageHeader } from '@/app/page-header';
import { SortHeader } from '@/components/sort-header';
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
import { themeColor } from '@/lib/charts';
import { Chart, useThemeValues } from '@/lib/charts/chart';
import { sortRows, useTableSort, useTableSorting } from '@/lib/table-sort';
import { useSearchValue } from '@/lib/use-search-value';
import { cn } from '@/lib/utils';

import {
  attachmentWindows,
  formatBytes,
  useAttachments,
  type AttachedFile,
  type AttachmentWindow,
  type AttachmentsResponse,
  type RecentAttachments,
} from './api';
import { dayChartOptions } from './day-chart-options';

const title = 'Attachments';
const summary = 'Files recently attached to work items and test cases.';

const windowLabel: Record<AttachmentWindow, string> = { '7d': 'Last 7 days', '30d': 'Last 30 days' };
const number = new Intl.NumberFormat();

/**
 * Recently attached files (F-041) for the connection chosen in the header: totals, files per day with a table
 * view, per work item type (test cases first), and the most recently attached work items with their newest files
 * and links. F-045: each file shows its real type from its first bytes, a file whose name does not fit its content
 * is flagged with the reason, and a tile counts them. The window, project, and the test-cases-only and
 * mismatches-only switches are kept in the address.
 */
export function AttachmentsPage() {
  const user = useCurrentUser();
  const { connections, current } = useSelectedConnection();
  const collectionFilter = useCollectionFilter();
  const [windowValue, setWindow] = useSearchValue('window');
  const [project, setProject] = useSearchValue('project');
  const [testCasesValue, setTestCases] = useSearchValue('testCases');
  const [mismatchesValue, setMismatches] = useSearchValue('mismatches');
  // Only values the endpoint accepts reach it: anything else in the address falls back to the default.
  const window: AttachmentWindow = (attachmentWindows as readonly string[]).includes(windowValue)
    ? (windowValue as AttachmentWindow)
    : '7d';
  const testCases = testCasesValue === 'true';
  const mismatches = mismatchesValue === 'true';
  const attachments = useAttachments(
    current?.id,
    { window, project, testCases, mismatches },
    collectionFilter.collection,
  );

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
      return <Loading label="Loading attachments" />;
    }
    if (connections.isError) {
      return (
        <ErrorPanel message="Connections could not be loaded." onRetry={() => void connections.refetch()} />
      );
    }
    if (current === undefined) {
      return (
        <EmptyState icon={Paperclip} title="No Azure DevOps connection yet">
          {isAdmin(user.data) ? (
            <p>
              Recently attached files appear here once a connection is added.{' '}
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
    if (attachments.isPending) {
      return <Loading label="Loading attachments" />;
    }
    if (attachments.isError) {
      return (
        <ErrorPanel message="Attachments could not be loaded." onRetry={() => void attachments.refetch()} />
      );
    }
    return (
      <Board
        data={attachments.data}
        window={window}
        project={project}
        testCases={testCases}
        mismatches={mismatches}
        onWindow={(next) => {
          setWindow(next === '7d' ? '' : next);
        }}
        onProject={setProject}
        onTestCases={(next) => {
          setTestCases(next ? 'true' : '');
        }}
        onMismatches={(next) => {
          setMismatches(next ? 'true' : '');
        }}
      />
    );
  }
}

type BoardProps = {
  data: AttachmentsResponse;
  window: AttachmentWindow;
  project: string;
  testCases: boolean;
  mismatches: boolean;
  onWindow: (window: AttachmentWindow) => void;
  onProject: (project: string) => void;
  onTestCases: (testCases: boolean) => void;
  onMismatches: (mismatches: boolean) => void;
};

function Board({
  data,
  window,
  project,
  testCases,
  mismatches,
  onWindow,
  onProject,
  onTestCases,
  onMismatches,
}: BoardProps) {
  const neverCollected = data.freshness.every((freshness) => freshness.asOf === null);
  const projects =
    project !== '' && !data.projects.includes(project) ? [...data.projects, project] : data.projects;
  const scope = windowLabel[window].toLowerCase();

  return (
    <div className="flex min-w-0 flex-col gap-6">
      <StaleBanner freshness={data.freshness} />
      {neverCollected ? (
        <NotCollected icon={Paperclip}>
          <p>
            The collector reads this connection&apos;s attachments every 15 minutes. They appear here after
            its first run.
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
              {attachmentWindows.map((option) => (
                <button
                  key={option}
                  type="button"
                  aria-pressed={option === window}
                  onClick={() => {
                    onWindow(option);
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
              <input
                type="checkbox"
                checked={testCases}
                onChange={(event) => {
                  onTestCases(event.target.checked);
                }}
                className="size-4 accent-(--ap-accent)"
              />
              Test cases only
            </label>
            <label className="flex items-center gap-2 text-sm">
              <input
                type="checkbox"
                checked={mismatches}
                onChange={(event) => {
                  onMismatches(event.target.checked);
                }}
                className="size-4 accent-(--ap-accent)"
              />
              Mismatches only
            </label>
          </div>
          {data.summary.attachments === 0 && mismatches ? (
            <EmptyState icon={ShieldCheck} title="No mismatches">
              <p>{`No file attached${testCases ? ' to test cases' : ''} in the ${scope} has a name that hides what it is.`}</p>
            </EmptyState>
          ) : data.summary.attachments === 0 ? (
            <EmptyState icon={Paperclip} title="Nothing attached">
              <p>{`No files were attached${testCases ? ' to test cases' : ''} in the ${scope}.`}</p>
            </EmptyState>
          ) : (
            <>
              <SummaryTiles data={data} />
              <DaysCard data={data} window={window} />
              <TypesCard data={data} />
              <RecentCard items={data.recent} />
            </>
          )}
        </>
      )}
    </div>
  );
}

function SummaryTiles({ data }: { data: AttachmentsResponse }) {
  const { summary: totals } = data;
  return (
    <section aria-label="Summary" className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
      <Tile
        label="Files attached"
        value={number.format(totals.attachments)}
        note={`on ${number.format(totals.workItems)} work items`}
        icon={<Paperclip aria-hidden="true" className="size-5 text-accent" />}
      />
      <Tile
        label="Total size"
        value={formatBytes(totals.bytes)}
        icon={<HardDrive aria-hidden="true" className="size-5 text-muted-foreground" />}
      />
      <Tile
        label="Test cases"
        value={number.format(totals.testCases)}
        note="with new attachments"
        icon={<FileCheck2 aria-hidden="true" className="size-5 text-success" />}
      />
      <Tile
        label="Name doesn't match content"
        value={number.format(totals.mismatches)}
        note={[
          totals.mismatches > 0 ? 'to look at' : 'every checked name fits',
          ...(totals.unchecked > 0 ? [`${number.format(totals.unchecked)} not checked yet`] : []),
        ].join(' · ')}
        icon={
          totals.mismatches > 0 ? (
            <ShieldAlert aria-hidden="true" className="size-5 text-failure motion-safe:animate-pulse" />
          ) : (
            <ShieldCheck aria-hidden="true" className="size-5 text-success" />
          )
        }
      />
    </section>
  );
}

function Tile({
  label,
  value,
  icon,
  note,
}: {
  label: string;
  value: string;
  icon: ReactNode;
  note?: string | undefined;
}) {
  return (
    <GlassCard>
      <div role="group" aria-label={label} className="flex flex-col gap-1 p-4">
        <p className="flex items-center justify-between gap-2 text-sm text-muted-foreground">
          {label}
          {icon}
        </p>
        <p className="text-2xl font-semibold tabular-nums">{value}</p>
        {note === undefined ? null : <p className="text-xs text-muted-foreground">{note}</p>}
      </div>
    </GlassCard>
  );
}

function DaysCard({ data, window }: { data: AttachmentsResponse; window: AttachmentWindow }) {
  const [asTable, setAsTable] = useState(false);
  const colors = useThemeValues(() => ({
    bar: themeColor('--app-chart-2', '#4c58d9'),
    text: themeColor('--ap-fg', '#14142b'),
    muted: themeColor('--app-muted-fg', '#5c5c76'),
    grid: themeColor('--app-glass-border', '#d9d9e3'),
    surface: themeColor('--ap-surface', '#ffffff'),
  }));
  const options = useMemo(() => dayChartOptions(data.days, colors), [data.days, colors]);
  const days = useTableSort('days', ['date', 'attachments', 'bytes']);
  const dayRows = sortRows(data.days, days.sort, (day, column) =>
    column === 'attachments' ? day.attachments : column === 'bytes' ? day.bytes : day.date,
  );
  const label = `Files attached per day in the ${windowLabel[window].toLowerCase()}: ${String(data.summary.attachments)} files, ${formatBytes(data.summary.bytes)}`;
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="per-day" className="flex min-w-0 flex-col gap-4 p-6">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 id="per-day" className="text-lg font-semibold">
            Per day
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
              <caption className="sr-only">Files attached per day</caption>
              <thead>
                <tr className="border-b border-glass-border">
                  {(
                    [
                      ['date', 'Day'],
                      ['attachments', 'Files'],
                      ['bytes', 'Size'],
                    ] as const
                  ).map(([id, heading]) => (
                    <SortHeader
                      key={id}
                      sorted={days.ariaSort(id)}
                      onToggle={() => {
                        days.toggle(id);
                      }}
                    >
                      {heading}
                    </SortHeader>
                  ))}
                </tr>
              </thead>
              <tbody>
                {dayRows.map((day) => (
                  <tr key={day.date} className="border-b border-glass-border last:border-0">
                    <th scope="row" className="px-3 py-1.5 font-normal">
                      {day.date}
                    </th>
                    <td className="px-3 py-1.5 tabular-nums">{number.format(day.attachments)}</td>
                    <td className="px-3 py-1.5 tabular-nums">{formatBytes(day.bytes)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : (
          <Chart options={options} label={label} height={220} />
        )}
      </section>
    </GlassCard>
  );
}

function TypesCard({ data }: { data: AttachmentsResponse }) {
  const { sort, toggle, ariaSort } = useTableSort('types', ['type', 'attachments', 'bytes']);
  const types = sortRows(data.types, sort, (type, column) =>
    column === 'attachments' ? type.attachments : column === 'bytes' ? type.bytes : type.type,
  );
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="by-type" className="flex min-w-0 flex-col gap-4 p-6">
        <h2 id="by-type" className="text-lg font-semibold">
          By work item type
        </h2>
        <table className="w-full text-left text-sm">
          <caption className="sr-only">Files attached by work item type</caption>
          <thead>
            <tr className="border-b border-glass-border">
              {(
                [
                  ['type', 'Type'],
                  ['attachments', 'Files'],
                  ['bytes', 'Size'],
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
            {types.map((type) => (
              <tr key={type.type} className="border-b border-glass-border last:border-0">
                <th scope="row" className="px-3 py-1.5 font-normal">
                  <span className="inline-flex items-center gap-1.5">
                    {type.isTestCase ? (
                      <FileCheck2 aria-hidden="true" className="size-3.5 text-success" />
                    ) : null}
                    {type.type}
                    {type.isTestCase ? <span className="sr-only"> (test case)</span> : null}
                  </span>
                </th>
                <td className="px-3 py-1.5 tabular-nums">{number.format(type.attachments)}</td>
                <td className="px-3 py-1.5 tabular-nums">{formatBytes(type.bytes)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
    </GlassCard>
  );
}

const recentColumns: ColumnDef<RecentAttachments>[] = [
  {
    id: 'workItem',
    accessorFn: (item) => `${item.type} ${String(item.workItemId)}: ${item.title}`,
    header: 'Work item',
    cell: ({ row }) => (
      <span className="flex min-w-48 flex-col gap-0.5">
        <a
          href={row.original.url}
          target="_blank"
          rel="noopener noreferrer"
          className="inline-flex items-start gap-1 font-medium text-accent underline-offset-4 hover:underline"
        >
          <span className="break-words">{`${row.original.type} ${String(row.original.workItemId)}: ${row.original.title}`}</span>
          <ExternalLink aria-hidden="true" className="mt-0.5 size-3.5 shrink-0" />
          <span className="sr-only">(opens in Azure DevOps)</span>
        </a>
        <span className="text-muted-foreground">{row.original.project}</span>
      </span>
    ),
  },
  {
    id: 'files',
    header: 'Files and real type',
    cell: ({ row }) => (
      <ul className="flex min-w-56 flex-col gap-1">
        {row.original.files.map((file, index) => (
          <FileLine key={`${String(index)}-${file.name}`} file={file} />
        ))}
      </ul>
    ),
  },
  {
    id: 'count',
    accessorFn: (item) => item.attachments,
    header: 'Files',
    cell: ({ row }) => (
      <span className="whitespace-nowrap tabular-nums">{`${number.format(row.original.attachments)} · ${formatBytes(row.original.bytes)}`}</span>
    ),
  },
  {
    id: 'last',
    accessorFn: (item) => new Date(item.lastAttached),
    header: 'Last attached',
    cell: ({ row }) => (
      <time
        dateTime={row.original.lastAttached}
        title={new Date(row.original.lastAttached).toLocaleString()}
        className="whitespace-nowrap"
      >
        {`${durationSince(row.original.lastAttached)} ago`}
      </time>
    ),
  },
  { id: 'collection', accessorKey: 'collection', header: 'Collection' },
];

/** A file name (as text), its real type, and, when the name does not fit the content, a warning with the reason. */
function FileLine({ file }: { file: AttachedFile }) {
  return (
    <li className="flex flex-col gap-0.5">
      <span className="inline-flex flex-wrap items-center gap-1.5">
        {file.mismatch === null ? (
          <Paperclip aria-hidden="true" className="size-3 shrink-0 text-muted-foreground" />
        ) : (
          <TriangleAlert
            aria-hidden="true"
            className="size-3.5 shrink-0 text-failure motion-safe:animate-pulse"
          />
        )}
        <span className="break-all">{file.name}</span>
        <span
          className={cn(
            'whitespace-nowrap rounded border px-1.5 text-xs',
            file.mismatch === null
              ? 'border-glass-border text-muted-foreground'
              : 'border-failure font-medium text-failure',
          )}
        >
          {file.realTypeName ?? 'not checked yet'}
        </span>
      </span>
      {file.mismatch === null ? null : (
        <span className="text-xs text-failure">
          <span className="sr-only">Name doesn&apos;t match content: </span>
          {file.mismatch}
        </span>
      )}
    </li>
  );
}

function RecentCard({ items }: { items: RecentAttachments[] }) {
  // The Collection column only when the page shows several collections (F-077).
  const showCollection = useShowCollectionColumn();
  const { toggle, ariaSort, sorting, defaultColumn } = useTableSorting('recent', [
    'workItem',
    'count',
    'last',
    'collection',
  ]);
  // TanStack Table 8 returns functions React's compiler cannot memoize; the app does not use the compiler.
  // eslint-disable-next-line react-hooks/incompatible-library
  const table = useReactTable({
    data: items,
    columns: recentColumns,
    state: { sorting, columnVisibility: { collection: showCollection } },
    defaultColumn,
    getCoreRowModel: getCoreRowModel(),
    getSortedRowModel: getSortedRowModel(),
    getRowId: (item) => `${item.collection}/${String(item.workItemId)}`,
  });
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="recently-attached" className="flex min-w-0 flex-col gap-4 p-6">
        <h2 id="recently-attached" className="text-lg font-semibold">
          Recently attached
        </h2>
        <div className="min-w-0 overflow-x-auto">
          <table className="w-full text-left text-sm">
            <caption className="sr-only">Work items with recently attached files</caption>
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
      </section>
    </GlassCard>
  );
}
