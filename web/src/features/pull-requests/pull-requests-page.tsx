import {
  flexRender,
  getCoreRowModel,
  getSortedRowModel,
  useReactTable,
  type ColumnDef,
} from '@tanstack/react-table';
import {
  CircleCheck,
  ExternalLink,
  GitMerge,
  GitPullRequest,
  Hourglass,
  MessageSquareWarning,
  Timer,
  TriangleAlert,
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
import { SortHeader } from '@/components/sort-header';
import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import { isAdmin, useCurrentUser } from '@/features/auth/current-user';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { ErrorPanel, Loading, StaleBanner } from '@/features/ops/board-states';
import { formatWait } from '@/features/queue/format';
import { themeColor } from '@/lib/charts';
import { Chart, useThemeValues } from '@/lib/charts/chart';
import { sortRows, useTableSort, useTableSorting } from '@/lib/table-sort';
import { useSearchValue } from '@/lib/use-search-value';
import { cn } from '@/lib/utils';

import { ageChartOptions, ageLabels } from './age-chart-options';
import {
  pullRequestWindows,
  usePullRequests,
  type OpenPullRequest,
  type PullRequestWindow,
  type PullRequestsResponse,
  type RepositoryPullRequests,
} from './api';

const title = 'Pull requests';
const summary = 'Pull request health across repositories.';

const windowLabel: Record<PullRequestWindow, string> = { '7d': 'Last 7 days', '30d': 'Last 30 days' };
const number = new Intl.NumberFormat();

const formatHours = (hours: number | null) => (hours === null ? '—' : formatWait(hours * 3600));
const formatDays = (days: number | null) =>
  days === null
    ? '—'
    : days < 1
      ? formatWait(days * 86_400)
      : `${new Intl.NumberFormat(undefined, { maximumFractionDigits: 1 }).format(days)} d`;

/**
 * Pull request health (F-043) for the connection chosen in the header: open pull requests by age and what needs
 * attention (drafts apart), those closed in the window with their time to complete, each repository, and the
 * oldest open ones with links. The window and the project and repository filters are kept in the address.
 */
export function PullRequestsPage() {
  const user = useCurrentUser();
  const { connections, current } = useSelectedConnection();
  const collectionFilter = useCollectionFilter();
  const [windowValue, setWindow] = useSearchValue('window');
  const [project, setProject] = useSearchValue('project');
  const [repository, setRepository] = useSearchValue('repository');
  // Only values the endpoint accepts reach it: anything else in the address falls back to the default.
  const window: PullRequestWindow = (pullRequestWindows as readonly string[]).includes(windowValue)
    ? (windowValue as PullRequestWindow)
    : '7d';
  const pullRequests = usePullRequests(
    current?.id,
    { window, project, repository },
    collectionFilter.collection,
  );

  return (
    <div className="mx-auto min-w-0 max-w-6xl">
      <PageHeader
        title={title}
        summary={summary}
        actions={<CollectionFilter filter={collectionFilter} resets={['project', 'repository']} />}
      />
      {render()}
    </div>
  );

  function render() {
    if (connections.isPending) {
      return <Loading label="Loading pull requests" />;
    }
    if (connections.isError) {
      return (
        <ErrorPanel message="Connections could not be loaded." onRetry={() => void connections.refetch()} />
      );
    }
    if (current === undefined) {
      return (
        <EmptyState icon={GitPullRequest} title="No Azure DevOps connection yet">
          {isAdmin(user.data) ? (
            <p>
              Pull request health appears here once a connection is added.{' '}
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
    if (pullRequests.isPending) {
      return <Loading label="Loading pull requests" />;
    }
    if (pullRequests.isError) {
      return (
        <ErrorPanel
          message="Pull requests could not be loaded."
          onRetry={() => void pullRequests.refetch()}
        />
      );
    }
    return (
      <Board
        data={pullRequests.data}
        window={window}
        project={project}
        repository={repository}
        onWindow={(next) => {
          setWindow(next === '7d' ? '' : next);
        }}
        onProject={(next) => {
          // A repository belongs to one project: a new project clears the repository, in the same navigation.
          setProject(next, { repository: '' });
        }}
        onRepository={setRepository}
      />
    );
  }
}

type BoardProps = {
  data: PullRequestsResponse;
  window: PullRequestWindow;
  project: string;
  repository: string;
  onWindow: (window: PullRequestWindow) => void;
  onProject: (project: string) => void;
  onRepository: (repository: string) => void;
};

function Board({ data, window, project, repository, onWindow, onProject, onRepository }: BoardProps) {
  const neverCollected = data.freshness.every((freshness) => freshness.asOf === null);
  const projects =
    project !== '' && !data.projects.includes(project) ? [...data.projects, project] : data.projects;
  const repositories = data.repositoryChoices.filter(
    (choice) =>
      project === '' || choice.project.localeCompare(project, undefined, { sensitivity: 'base' }) === 0,
  );
  const nothing =
    data.open.total === 0 &&
    data.open.drafts === 0 &&
    data.closed.completed === 0 &&
    data.closed.abandoned === 0;

  return (
    <div className="flex min-w-0 flex-col gap-6">
      <StaleBanner freshness={data.freshness} />
      {neverCollected ? (
        <NotCollected icon={GitPullRequest}>
          <p>
            The collector reads this connection&apos;s pull requests every 5 minutes. They appear here after
            its first run.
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
              <span>Repository</span>
              <select
                value={repository}
                onChange={(event) => {
                  onRepository(event.target.value);
                }}
                className="h-9 max-w-64 rounded-md border border-control-border bg-surface px-2 text-sm"
              >
                <option value="">All repositories</option>
                {repositories.map((choice) => (
                  <option key={`${choice.project}/${choice.repository}`} value={choice.repository}>
                    {project === '' ? `${choice.repository} (${choice.project})` : choice.repository}
                  </option>
                ))}
              </select>
            </label>
          </div>
          {nothing ? (
            <EmptyState icon={GitPullRequest} title="No pull requests">
              <p>{`No pull requests are open, and none closed in the ${windowLabel[window].toLowerCase()}.`}</p>
            </EmptyState>
          ) : (
            <>
              <SummaryTiles data={data} window={window} />
              <AgeCard data={data} />
              <OldestCard pullRequests={data.oldest} />
              <RepositoriesCard repositories={data.repositories} />
            </>
          )}
        </>
      )}
    </div>
  );
}

function WindowSwitch({
  value,
  onChange,
}: {
  value: PullRequestWindow;
  onChange: (window: PullRequestWindow) => void;
}) {
  return (
    <div
      role="group"
      aria-label="Time window"
      className="inline-flex rounded-md border border-control-border p-0.5"
    >
      {pullRequestWindows.map((option) => (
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

function SummaryTiles({ data, window }: { data: PullRequestsResponse; window: PullRequestWindow }) {
  const { open, closed } = data;
  const attention = (count: number, Icon: typeof Hourglass) =>
    count > 0 ? (
      <Icon aria-hidden="true" className="size-5 text-warning motion-safe:animate-pulse" />
    ) : (
      <CircleCheck aria-hidden="true" className="size-5 text-success" />
    );
  return (
    <section aria-label="Summary" className="grid grid-cols-2 gap-4 lg:grid-cols-3">
      <Tile
        label="Open"
        value={number.format(open.total)}
        note={open.drafts > 0 ? `+ ${number.format(open.drafts)} drafts` : undefined}
        icon={<GitPullRequest aria-hidden="true" className="size-5 text-accent" />}
      />
      <Tile
        label="Waiting on reviewers"
        value={number.format(open.waitingOnReviewers)}
        tone={open.waitingOnReviewers > 0 ? 'text-warning' : undefined}
        icon={attention(open.waitingOnReviewers, Hourglass)}
      />
      <Tile
        label="Changes requested"
        value={number.format(open.changesRequested)}
        tone={open.changesRequested > 0 ? 'text-warning' : undefined}
        icon={attention(open.changesRequested, MessageSquareWarning)}
      />
      <Tile
        label="Merge conflicts"
        value={number.format(open.conflicts)}
        tone={open.conflicts > 0 ? 'text-failure' : undefined}
        icon={
          open.conflicts > 0 ? (
            <TriangleAlert aria-hidden="true" className="size-5 text-failure motion-safe:animate-pulse" />
          ) : (
            <CircleCheck aria-hidden="true" className="size-5 text-success" />
          )
        }
      />
      <Tile
        label="Completed"
        value={number.format(closed.completed)}
        note={`${windowLabel[window].toLowerCase()}, ${number.format(closed.abandoned)} abandoned`}
        icon={<GitMerge aria-hidden="true" className="size-5 text-success" />}
      />
      <Tile
        label="Time to complete"
        value={formatHours(closed.medianHoursToComplete)}
        note={
          closed.p90HoursToComplete === null
            ? undefined
            : `median; 90% within ${formatHours(closed.p90HoursToComplete)}`
        }
        icon={<Timer aria-hidden="true" className="size-5 text-muted-foreground" />}
      />
    </section>
  );
}

function Tile({
  label,
  value,
  icon,
  tone,
  note,
}: {
  label: string;
  value: string;
  icon: ReactNode;
  tone?: string | undefined;
  note?: string | undefined;
}) {
  return (
    <GlassCard>
      <div role="group" aria-label={label} className="flex flex-col gap-1 p-4">
        <p className="flex items-center justify-between gap-2 text-sm text-muted-foreground">
          {label}
          {icon}
        </p>
        <p className={cn('text-2xl font-semibold tabular-nums', tone)}>{value}</p>
        {note === undefined ? null : <p className="text-xs text-muted-foreground">{note}</p>}
      </div>
    </GlassCard>
  );
}

function AgeCard({ data }: { data: PullRequestsResponse }) {
  const [asTable, setAsTable] = useState(false);
  const colors = useThemeValues(() => ({
    bar: themeColor('--app-chart-2', '#4c58d9'),
    old: themeColor('--app-warning', '#945800'),
    text: themeColor('--ap-fg', '#14142b'),
    muted: themeColor('--app-muted-fg', '#5c5c76'),
    grid: themeColor('--app-glass-border', '#d9d9e3'),
    surface: themeColor('--ap-surface', '#ffffff'),
  }));
  const options = useMemo(() => ageChartOptions(data.open.ages, colors), [data.open.ages, colors]);
  const old = data.open.ages
    .filter((age) => age.bucket === '7to30d' || age.bucket === 'over30d')
    .reduce((sum, age) => sum + age.count, 0);
  const { sort, toggle, ariaSort } = useTableSort('pr-ages', ['age', 'open']);
  // An age sorts by its bucket's place, youngest first, as the API lists them.
  const ages = sortRows(
    data.open.ages.map((age, place) => ({ ...age, place })),
    sort,
    (age, column) => (column === 'open' ? age.count : age.place),
  );
  const label = `Open pull requests by age, drafts apart: ${String(data.open.total)} open, ${String(old)} older than 7 days`;
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="open-by-age" className="flex min-w-0 flex-col gap-4 p-6">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 id="open-by-age" className="text-lg font-semibold">
            Open by age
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
          <table className="w-full text-left text-sm">
            <caption className="sr-only">Open pull requests by age</caption>
            <thead>
              <tr className="border-b border-glass-border">
                <SortHeader
                  sorted={ariaSort('age')}
                  onToggle={() => {
                    toggle('age');
                  }}
                >
                  Age
                </SortHeader>
                <SortHeader
                  sorted={ariaSort('open')}
                  onToggle={() => {
                    toggle('open');
                  }}
                >
                  Open
                </SortHeader>
              </tr>
            </thead>
            <tbody>
              {ages.map((age) => (
                <tr key={age.bucket} className="border-b border-glass-border last:border-0">
                  <th scope="row" className="px-3 py-1.5 font-normal">
                    {ageLabels[age.bucket] ?? age.bucket}
                  </th>
                  <td className="px-3 py-1.5 tabular-nums">{number.format(age.count)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        ) : (
          <Chart options={options} label={label} height={220} />
        )}
      </section>
    </GlassCard>
  );
}

function ReviewState({ pr }: { pr: OpenPullRequest }) {
  const parts: ReactNode[] = [];
  if (pr.approvals > 0) {
    parts.push(
      <span key="approved" className="inline-flex items-center gap-1 text-success">
        <CircleCheck aria-hidden="true" className="size-3.5" />
        {`${String(pr.approvals)} approved`}
      </span>,
    );
  }
  if (pr.rejections > 0) {
    parts.push(
      <span key="rejected" className="inline-flex items-center gap-1 text-failure">
        <TriangleAlert aria-hidden="true" className="size-3.5" />
        {`${String(pr.rejections)} rejected`}
      </span>,
    );
  }
  if (pr.waitingForAuthor > 0) {
    parts.push(
      <span key="waiting" className="inline-flex items-center gap-1 text-warning">
        <MessageSquareWarning aria-hidden="true" className="size-3.5" />
        {`${String(pr.waitingForAuthor)} waiting for author`}
      </span>,
    );
  }
  if (parts.length === 0) {
    parts.push(
      <span key="none" className="inline-flex items-center gap-1 text-muted-foreground">
        <Hourglass aria-hidden="true" className="size-3.5" />
        No review yet
      </span>,
    );
  }
  if (pr.requiredWithoutVote > 0) {
    parts.push(
      <span
        key="required"
        className="text-muted-foreground"
      >{`${String(pr.requiredWithoutVote)} required to vote`}</span>,
    );
  }
  return <span className="flex flex-col gap-0.5">{parts}</span>;
}

const oldestColumns: ColumnDef<OpenPullRequest>[] = [
  {
    id: 'title',
    accessorFn: (pr) => pr.title,
    header: 'Pull request',
    cell: ({ row }) => (
      <span className="flex min-w-48 flex-col gap-0.5">
        <a
          href={row.original.url}
          target="_blank"
          rel="noopener noreferrer"
          className="inline-flex items-start gap-1 font-medium text-accent underline-offset-4 hover:underline"
        >
          <span className="break-words">{`!${String(row.original.pullRequestId)} ${row.original.title}`}</span>
          <ExternalLink aria-hidden="true" className="mt-0.5 size-3.5 shrink-0" />
          <span className="sr-only">(opens in Azure DevOps)</span>
        </a>
        {row.original.conflicts ? (
          <span className="inline-flex items-center gap-1 text-xs text-failure">
            <TriangleAlert aria-hidden="true" className="size-3" />
            Merge conflicts
          </span>
        ) : null}
      </span>
    ),
  },
  {
    id: 'repository',
    accessorFn: (pr) => pr.repository,
    header: 'Repository',
    cell: ({ row }) => (
      <span className="flex flex-col">
        <span>{row.original.repository}</span>
        <span className="text-muted-foreground">{row.original.project}</span>
      </span>
    ),
  },
  {
    id: 'age',
    accessorFn: (pr) => pr.ageDays,
    header: 'Open for',
    cell: ({ row }) => (
      <span className={cn('whitespace-nowrap tabular-nums', row.original.ageDays >= 7 && 'text-warning')}>
        {formatDays(row.original.ageDays)}
      </span>
    ),
  },
  {
    id: 'review',
    // Sorted by approvals: the review state is several counts, and approvals say most about how near it is to done.
    accessorFn: (pr) => pr.approvals,
    header: 'Review',
    cell: ({ row }) => <ReviewState pr={row.original} />,
  },
  { id: 'collection', accessorKey: 'collection', header: 'Collection' },
];

function OldestCard({ pullRequests }: { pullRequests: OpenPullRequest[] }) {
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="oldest-open" className="flex min-w-0 flex-col gap-4 p-6">
        <h2 id="oldest-open" className="text-lg font-semibold">
          Oldest open
        </h2>
        {pullRequests.length === 0 ? (
          <p className="flex items-center gap-2 text-sm text-muted-foreground">
            <CircleCheck aria-hidden="true" className="size-4 text-success" />
            No pull requests are open, apart from drafts.
          </p>
        ) : (
          <DataTable
            sortKey="pr-oldest"
            rows={pullRequests}
            columns={oldestColumns}
            caption="Oldest open pull requests"
            rowId={(pr) => `${pr.collection}/${String(pr.pullRequestId)}`}
          />
        )}
      </section>
    </GlassCard>
  );
}

const repositoryColumns: ColumnDef<RepositoryPullRequests>[] = [
  {
    id: 'repository',
    accessorFn: (item) => item.repository,
    header: 'Repository',
    cell: ({ row }) => (
      <span className="flex flex-col">
        <span className="font-medium">{row.original.repository}</span>
        <span className="text-muted-foreground">{row.original.project}</span>
      </span>
    ),
  },
  {
    id: 'open',
    accessorFn: (item) => item.open,
    header: 'Open',
    cell: ({ row }) => number.format(row.original.open),
  },
  {
    id: 'oldest',
    accessorFn: (item) => item.oldestOpenDays,
    header: 'Oldest open',
    cell: ({ row }) => formatDays(row.original.oldestOpenDays),
  },
  {
    id: 'completed',
    accessorFn: (item) => item.completed,
    header: 'Completed',
    cell: ({ row }) => number.format(row.original.completed),
  },
  {
    id: 'median',
    accessorFn: (item) => item.medianHoursToComplete,
    header: 'Median time to complete',
    cell: ({ row }) => formatHours(row.original.medianHoursToComplete),
  },
  { id: 'collection', accessorKey: 'collection', header: 'Collection' },
];

function RepositoriesCard({ repositories }: { repositories: RepositoryPullRequests[] }) {
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="by-repository" className="flex min-w-0 flex-col gap-4 p-6">
        <h2 id="by-repository" className="text-lg font-semibold">
          By repository
        </h2>
        <DataTable
          sortKey="pr-repos"
          rows={repositories}
          columns={repositoryColumns}
          caption="Pull requests by repository"
          rowId={(item) => `${item.collection}/${item.project}/${item.repository}`}
        />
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
