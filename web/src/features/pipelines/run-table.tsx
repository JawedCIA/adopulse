import {
  createColumnHelper,
  flexRender,
  getCoreRowModel,
  getFilteredRowModel,
  getPaginationRowModel,
  getSortedRowModel,
  useReactTable,
  type PaginationState,
} from '@tanstack/react-table';
import {
  ChevronDown,
  ChevronRight,
  CircleCheck,
  CircleDashed,
  ExternalLink,
  Timer,
  TriangleAlert,
  type LucideIcon,
} from 'lucide-react';
import { Fragment, useId, useMemo, useState } from 'react';

import { useShowCollectionColumn } from '@/components/collection-filter';
import { SortHeader } from '@/components/sort-header';
import { Button } from '@/components/ui/button';
import { formatWait } from '@/features/queue/format';
import { inputClass } from '@/features/settings/form-field';
import { useTableSorting, type TableSort } from '@/lib/table-sort';
import { cn } from '@/lib/utils';

import type { RunningPipeline } from './api';
import { runStatus, type RunStatus } from './run-status';
import { StagePips } from './stage-strip';

/** Rows per page: a busy server has many runs at once. */
export const RUN_PAGE_SIZE = 25;

/** The columns the table sorts by (F-080), and its own order: longest running first. */
const SORT_COLUMNS = ['pipeline', 'project', 'elapsed', 'status', 'collection'];
const LONGEST_FIRST: TableSort = { column: 'elapsed', direction: 'desc' };

/** How bad each status is, for sorting (F-080): worst first. */
const statusRank: Record<RunStatus, number> = { stuck: 0, over: 1, onTime: 2, noHistory: 3 };

const statusText: Record<RunStatus, string> = {
  stuck: 'Stuck',
  over: 'Over typical',
  onTime: 'On time',
  noHistory: 'No history',
};

const statusTone: Record<RunStatus, string> = {
  stuck: 'border-warning/60 text-warning',
  over: 'border-warning/40 text-warning',
  onTime: 'border-success/50 text-success',
  noHistory: 'border-glass-border text-muted-foreground',
};

// A stuck run's icon pulses to catch the eye; motion stops under reduced motion.
const statusIcon: Record<RunStatus, { icon: LucideIcon; motion?: string }> = {
  stuck: { icon: TriangleAlert, motion: 'motion-safe:animate-pulse' },
  over: { icon: Timer },
  onTime: { icon: CircleCheck },
  noHistory: { icon: CircleDashed },
};

/** The background tint for a run's status: amber for stuck, a lighter amber for over typical, none otherwise. */
export const statusTint: Record<RunStatus, string> = {
  stuck: 'bg-warning/15',
  over: 'bg-warning/[0.07]',
  onTime: '',
  noHistory: '',
};

/** A run's status as a badge: an icon and a word, never color alone. */
export function StatusBadge({ status }: { status: RunStatus }) {
  const { icon: Icon, motion } = statusIcon[status];
  return (
    <span
      className={cn(
        'inline-flex items-center gap-1 whitespace-nowrap rounded-full border px-2 py-0.5 text-xs font-medium',
        statusTone[status],
      )}
    >
      <Icon aria-hidden="true" className={cn('size-3.5', motion)} />
      {statusText[status]}
    </span>
  );
}

/** A short-lived "New" chip that fades after a few seconds (it stays put under reduced motion). */
export function NewChip() {
  return (
    <span className="app-fade-out ml-2 inline-flex rounded-full bg-accent/20 px-1.5 text-[0.65rem] font-semibold tracking-wide text-accent uppercase">
      New
    </span>
  );
}

/** A run's key across collections, for list keys and arrivals. */
export function runKey(run: RunningPipeline): string {
  return `${run.collection}/${String(run.buildId)}`;
}

export function runName(run: RunningPipeline): string {
  return `${run.pipelineName} #${run.buildNumber}`;
}

/** Elapsed against typical time: a small bar and "12m / 10m" text. */
export function ElapsedBar({
  elapsed,
  typical,
  stuck,
}: {
  elapsed: number | null;
  typical: number | null;
  stuck: boolean;
}) {
  const share =
    elapsed !== null && typical !== null && typical > 0 ? Math.min(100, (elapsed / typical) * 100) : null;
  return (
    <span className="flex min-w-32 flex-col gap-1">
      <span className="text-xs tabular-nums">
        {elapsed === null ? '—' : formatWait(elapsed)}
        <span className="text-muted-foreground">{typical === null ? '' : ` / ${formatWait(typical)}`}</span>
      </span>
      {share === null ? null : (
        <span aria-hidden="true" className="block h-1.5 w-full overflow-hidden rounded-full bg-glass-border">
          <span
            className={cn('block h-full rounded-full', stuck || share >= 100 ? 'bg-warning' : 'bg-accent')}
            style={{ width: `${String(share)}%` }}
          />
        </span>
      )}
    </span>
  );
}

const column = createColumnHelper<RunningPipeline>();

function columnsFor(elapsedOf: (run: RunningPipeline) => number | null, arrived: Set<string>) {
  return [
    column.accessor(runName, {
      id: 'pipeline',
      header: 'Pipeline',
      cell: (cell) => (
        <span className="whitespace-nowrap font-medium">
          {cell.getValue()}
          {arrived.has(runKey(cell.row.original)) ? <NewChip /> : null}
        </span>
      ),
    }),
    column.accessor('project', { header: 'Project' }),
    column.display({
      id: 'stages',
      header: 'Stages',
      cell: (cell) => <StagePips stages={cell.row.original.stages} />,
    }),
    column.accessor((run) => elapsedOf(run), {
      id: 'elapsed',
      header: 'Elapsed / usual',
      cell: (cell) => {
        const run = cell.row.original;
        return <ElapsedBar elapsed={elapsedOf(run)} typical={run.typicalSeconds} stuck={run.stuck} />;
      },
    }),
    column.accessor((run) => runStatus(run, elapsedOf(run)), {
      id: 'status',
      header: 'Status',
      cell: (cell) => <StatusBadge status={cell.getValue()} />,
      // Ascending is worst first: stuck, over typical, on time, then no history.
      sortingFn: (a, b, id) => statusRank[a.getValue<RunStatus>(id)] - statusRank[b.getValue<RunStatus>(id)],
    }),
    column.display({
      id: 'open',
      header: () => <span className="sr-only">Link</span>,
      cell: (cell) => (
        <a
          href={cell.row.original.url}
          target="_blank"
          rel="noopener noreferrer"
          aria-label={`Open ${runName(cell.row.original)} in Azure DevOps`}
          className="inline-flex text-accent"
        >
          <ExternalLink aria-hidden="true" className="size-4" />
        </a>
      ),
    }),
    column.accessor('collection', { id: 'collection', header: 'Collection' }),
  ];
}

type RunTableProps = {
  runs: RunningPipeline[];
  elapsedOf: (run: RunningPipeline) => number | null;
  /** Runs that just appeared: their row glows once and carries a "New" chip. */
  arrived: Set<string>;
  /** Grouped under collapsible project headings (all runs, no paging) instead of 25 per page. */
  grouped: boolean;
  onGrouped: (grouped: boolean) => void;
};

/**
 * Every running run: sortable, filterable by pipeline name, 25 per page or grouped by project; rows
 * are tinted by status; scrolls inside its card on narrow screens.
 */
export function RunTable({ runs, elapsedOf, arrived, grouped, onGrouped }: RunTableProps) {
  const filterId = useId();
  const { toggle, ariaSort, sorting, defaultColumn } = useTableSorting('runs', SORT_COLUMNS, LONGEST_FIRST);
  const [filter, setFilter] = useState('');
  const [pagination, setPagination] = useState<PaginationState>({ pageIndex: 0, pageSize: RUN_PAGE_SIZE });
  const [collapsed, setCollapsed] = useState<Set<string>>(new Set());
  // Stable between renders, as in the agents table: a new array every render never settles.
  const columnFilters = useMemo(() => [{ id: 'pipeline', value: filter }], [filter]);
  const columns = useMemo(() => columnsFor(elapsedOf, arrived), [elapsedOf, arrived]);

  // The Collection column only when the page shows several collections (F-077).
  const showCollection = useShowCollectionColumn();
  // TanStack Table 8 returns functions React's compiler cannot memoize; the app does not use the compiler.
  // eslint-disable-next-line react-hooks/incompatible-library
  const table = useReactTable({
    data: runs,
    columns,
    state: { sorting, columnFilters, pagination, columnVisibility: { collection: showCollection } },
    defaultColumn,
    onPaginationChange: setPagination,
    getCoreRowModel: getCoreRowModel(),
    getSortedRowModel: getSortedRowModel(),
    getFilteredRowModel: getFilteredRowModel(),
    getPaginationRowModel: getPaginationRowModel(),
    autoResetPageIndex: false,
  });
  const matching = table.getFilteredRowModel().rows.length;
  const pageCount = Math.max(1, Math.ceil(matching / RUN_PAGE_SIZE));
  if (pagination.pageIndex >= pageCount) {
    setPagination({ pageIndex: pageCount - 1, pageSize: RUN_PAGE_SIZE });
  }
  const visibleColumns = table.getVisibleLeafColumns().length;
  // Grouped: every matching row in sort order, under its project; otherwise one page.
  const rows = grouped ? table.getPrePaginationRowModel().rows : table.getRowModel().rows;
  const groups = grouped
    ? [...new Set(rows.map((row) => row.original.project))]
        .sort((a, b) => a.localeCompare(b, undefined, { sensitivity: 'base' }))
        .map((project) => ({ project, rows: rows.filter((row) => row.original.project === project) }))
    : [{ project: '', rows }];
  const first = matching === 0 ? 0 : pagination.pageIndex * RUN_PAGE_SIZE + 1;
  const last = Math.min(matching, (pagination.pageIndex + 1) * RUN_PAGE_SIZE);

  return (
    <div className="flex min-w-0 flex-col gap-4">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div className="flex flex-col gap-1.5 sm:w-72">
          <label htmlFor={filterId} className="text-sm font-medium">
            Filter by pipeline
          </label>
          <input
            id={filterId}
            className={inputClass}
            value={filter}
            onChange={(event) => {
              setFilter(event.target.value);
              setPagination({ pageIndex: 0, pageSize: RUN_PAGE_SIZE });
            }}
          />
        </div>
        <label className="flex items-center gap-2 text-sm">
          <input
            type="checkbox"
            checked={grouped}
            onChange={(event) => {
              onGrouped(event.target.checked);
            }}
            className="size-4 accent-(--ap-accent)"
          />
          Group by project
        </label>
      </div>
      <div className="min-w-0 overflow-x-auto">
        <table className="w-full text-left text-sm">
          <caption className="sr-only">Running pipelines</caption>
          <thead>
            {table.getHeaderGroups().map((group) => (
              <tr key={group.id} className="border-b border-glass-border">
                {group.headers.map((header) => {
                  const label = flexRender(header.column.columnDef.header, header.getContext());
                  return header.column.getCanSort() ? (
                    <SortHeader
                      key={header.id}
                      sorted={ariaSort(header.column.id)}
                      onToggle={() => {
                        toggle(header.column.id);
                        setPagination({ pageIndex: 0, pageSize: RUN_PAGE_SIZE });
                      }}
                      className="whitespace-nowrap"
                    >
                      {label}
                    </SortHeader>
                  ) : (
                    <th
                      key={header.id}
                      scope="col"
                      className="whitespace-nowrap px-3 py-2 font-medium text-muted-foreground"
                    >
                      {label}
                    </th>
                  );
                })}
              </tr>
            ))}
          </thead>
          <tbody>
            {groups.map((group) => {
              const open = !grouped || !collapsed.has(group.project);
              const stuck = group.rows.filter((row) => row.original.stuck).length;
              return (
                <Fragment key={group.project}>
                  {grouped ? (
                    <tr className="border-b border-glass-border bg-glass">
                      <th scope="rowgroup" colSpan={visibleColumns} className="px-3 py-2 text-left">
                        <button
                          type="button"
                          aria-expanded={open}
                          onClick={() => {
                            const next = new Set(collapsed);
                            if (open) {
                              next.add(group.project);
                            } else {
                              next.delete(group.project);
                            }
                            setCollapsed(next);
                          }}
                          className="inline-flex flex-wrap items-center gap-2 text-sm font-semibold"
                        >
                          {open ? (
                            <ChevronDown aria-hidden="true" className="size-4" />
                          ) : (
                            <ChevronRight aria-hidden="true" className="size-4" />
                          )}
                          {group.project}
                          <span className="font-normal text-muted-foreground">{`· ${String(group.rows.length)} running`}</span>
                          {stuck > 0 ? (
                            <span className="inline-flex items-center gap-1 font-normal text-warning">
                              <TriangleAlert
                                aria-hidden="true"
                                className="size-3.5 motion-safe:animate-pulse"
                              />
                              {`${String(stuck)} stuck`}
                            </span>
                          ) : null}
                        </button>
                      </th>
                    </tr>
                  ) : null}
                  {open
                    ? group.rows.map((row) => {
                        const run = row.original;
                        return (
                          <tr
                            key={row.id}
                            className={cn(
                              'border-b border-glass-border/60 align-middle',
                              statusTint[runStatus(run, elapsedOf(run))],
                              arrived.has(runKey(run)) && 'app-arrive',
                            )}
                          >
                            {row.getVisibleCells().map((cell) => (
                              <td key={cell.id} className="px-3 py-2.5">
                                {flexRender(cell.column.columnDef.cell, cell.getContext())}
                              </td>
                            ))}
                          </tr>
                        );
                      })
                    : null}
                </Fragment>
              );
            })}
          </tbody>
        </table>
      </div>
      {matching === 0 && filter !== '' ? (
        <p className="text-sm text-muted-foreground">No pipeline names match the filter.</p>
      ) : null}
      {!grouped && matching > RUN_PAGE_SIZE ? (
        <nav aria-label="Run pages" className="flex flex-wrap items-center justify-between gap-3 text-sm">
          <p aria-live="polite">{`${String(first)}–${String(last)} of ${String(matching)}`}</p>
          <div className="flex gap-2">
            <Button
              size="sm"
              variant="outline"
              disabled={!table.getCanPreviousPage()}
              onClick={() => {
                table.previousPage();
              }}
            >
              Previous
            </Button>
            <Button
              size="sm"
              variant="outline"
              disabled={!table.getCanNextPage()}
              onClick={() => {
                table.nextPage();
              }}
            >
              Next
            </Button>
          </div>
        </nav>
      ) : null}
    </div>
  );
}
