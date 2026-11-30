import {
  createColumnHelper,
  flexRender,
  getCoreRowModel,
  getFilteredRowModel,
  getPaginationRowModel,
  getSortedRowModel,
  useReactTable,
  type PaginationState,
  type SortingState,
} from '@tanstack/react-table';
import { ArrowDown, ArrowUp } from 'lucide-react';
import { useId, useMemo, useState } from 'react';

import { useShowCollectionColumn } from '@/components/collection-filter';
import { Button } from '@/components/ui/button';
import type { PooledAgent } from '@/features/ops/api';
import { poolKey } from '@/features/ops/pool-choice';
import { inputClass } from '@/features/settings/form-field';
import { cn } from '@/lib/utils';

import { durationSince, humanize } from './format';

const column = createColumnHelper<PooledAgent>();

/** Rows per page: a large pool, or all pools, can hold hundreds of agents. */
export const PAGE_SIZE = 25;

function statusLabel(agent: PooledAgent): string {
  return agent.enabled ? humanize(agent.status) : 'Disabled';
}

/**
 * The table's columns; the version column marks drift against the agent's own pool's baseline
 * version. With several pools shown, a Pool column follows the agent's name.
 */
function columnsFor(baselines: Record<string, string | null>, showPool: boolean) {
  const pool = column.accessor('poolName', {
    id: 'pool',
    header: 'Pool',
    cell: (cell) => cell.getValue(),
  });
  return [
    column.accessor('name', {
      header: 'Agent',
      cell: (cell) => <span className="font-medium">{cell.getValue()}</span>,
    }),
    ...(showPool ? [pool] : []),
    column.accessor(statusLabel, {
      id: 'status',
      header: 'Status',
      cell: (cell) => {
        const label = cell.getValue();
        return (
          <span
            className={cn(
              'inline-flex rounded-full border px-2 py-0.5 text-xs',
              label === 'Online' && 'border-success/50 text-success',
              label === 'Offline' && 'border-failure/50 text-failure',
              label === 'Disabled' && 'border-glass-border text-muted-foreground',
            )}
          >
            {label}
          </span>
        );
      },
    }),
    column.accessor('version', {
      header: 'Version',
      cell: (cell) => {
        const agent = cell.row.original;
        const baselineVersion = baselines[poolKey(agent)] ?? null;
        return (
          <span className="flex flex-col">
            <span>{agent.version || '—'}</span>
            {agent.versionDrift === null || baselineVersion === null ? null : (
              <span className="text-xs text-warning">
                {`${agent.versionDrift === 'older' ? 'Older' : 'Newer'} than ${baselineVersion}`}
              </span>
            )}
          </span>
        );
      },
    }),
    column.accessor((agent) => agent.currentJobName ?? '', {
      id: 'currentJob',
      header: 'Current job',
      cell: (cell) => {
        const agent = cell.row.original;
        if (agent.busy && agent.currentJobName !== null) {
          const run = agent.currentRunName === null ? '' : ` #${agent.currentRunName}`;
          return (
            <span className="flex flex-col">
              <span>{`${agent.currentJobName}${run}`}</span>
              {agent.currentJobStartedAt === null ? null : (
                <span className="text-xs text-muted-foreground">{`since ${durationSince(agent.currentJobStartedAt)}`}</span>
              )}
            </span>
          );
        }
        return (
          <span className="text-muted-foreground">
            {agent.status === 'online' && agent.enabled ? 'Idle' : '—'}
          </span>
        );
      },
    }),
    column.accessor((agent) => agent.lastJobFinishedAt ?? '', {
      id: 'lastJob',
      header: 'Last job',
      cell: (cell) => {
        const agent = cell.row.original;
        if (agent.lastJobResult === null) {
          return <span className="text-muted-foreground">—</span>;
        }
        return (
          <span className="flex flex-col">
            <span
              className={
                agent.lastJobResult === 'succeeded'
                  ? 'text-success'
                  : agent.lastJobResult === 'failed'
                    ? 'text-failure'
                    : undefined
              }
            >
              {humanize(agent.lastJobResult)}
            </span>
            {agent.lastJobFinishedAt === null ? null : (
              <span className="text-xs text-muted-foreground">{`${durationSince(agent.lastJobFinishedAt)} ago`}</span>
            )}
          </span>
        );
      },
    }),
    column.accessor(
      (agent) => (agent.status === 'offline' && agent.statusChangedAt !== null ? agent.statusChangedAt : ''),
      {
        id: 'offlineFor',
        header: 'Offline for',
        cell: (cell) => {
          const since = cell.getValue();
          return since === '' ? <span className="text-muted-foreground">—</span> : durationSince(since);
        },
      },
    ),
    column.accessor('collection', { id: 'collection', header: 'Collection' }),
  ];
}

type AgentTableProps = {
  /** What the table lists, for screen readers: "Linux agents", "Agents in all pools". */
  caption: string;
  agents: PooledAgent[];
  /** Each pool's baseline version, by pool key. */
  baselines: Record<string, string | null>;
  showPool: boolean;
};

/** Agents of one pool or of all pools: sortable by each column, filterable by name, 25 per page. */
export function AgentTable({ caption, agents, baselines, showPool }: AgentTableProps) {
  const filterId = useId();
  const [sorting, setSorting] = useState<SortingState>([{ id: 'name', desc: false }]);
  const [filter, setFilter] = useState('');
  // Stable between renders: TanStack Table recomputes its filtered rows whenever this changes, so a
  // new array on every render made it recompute (and re-render) without end.
  const columnFilters = useMemo(() => [{ id: 'name', value: filter }], [filter]);

  const [pagination, setPagination] = useState<PaginationState>({ pageIndex: 0, pageSize: PAGE_SIZE });

  const columns = useMemo(() => columnsFor(baselines, showPool), [baselines, showPool]);

  // The Collection column only when the page shows several collections (F-077).
  const showCollection = useShowCollectionColumn();
  // TanStack Table 8 returns functions React's compiler cannot memoize, so the compiler would skip this
  // component. The app does not use the compiler at build time, so this changes nothing at run time.
  // eslint-disable-next-line react-hooks/incompatible-library
  const table = useReactTable({
    data: agents,
    columns,
    state: { sorting, columnFilters, pagination, columnVisibility: { collection: showCollection } },
    onSortingChange: setSorting,
    onPaginationChange: setPagination,
    getCoreRowModel: getCoreRowModel(),
    getSortedRowModel: getSortedRowModel(),
    getFilteredRowModel: getFilteredRowModel(),
    getPaginationRowModel: getPaginationRowModel(),
    // The page is reset by hand when the filter changes; an automatic reset queues a re-render on every
    // recompute and, with an unstable filter, never settles.
    autoResetPageIndex: false,
  });
  const matching = table.getFilteredRowModel().rows.length;
  const pageCount = Math.max(1, Math.ceil(matching / PAGE_SIZE));
  // After a refresh with fewer agents, a page past the end shows the last page instead.
  if (pagination.pageIndex >= pageCount) {
    setPagination({ pageIndex: pageCount - 1, pageSize: PAGE_SIZE });
  }
  const first = matching === 0 ? 0 : pagination.pageIndex * PAGE_SIZE + 1;
  const last = Math.min(matching, (pagination.pageIndex + 1) * PAGE_SIZE);

  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-col gap-1.5 sm:max-w-xs">
        <label htmlFor={filterId} className="text-sm font-medium">
          Filter agents by name
        </label>
        <input
          id={filterId}
          className={inputClass}
          value={filter}
          onChange={(event) => {
            setFilter(event.target.value);
            setPagination({ pageIndex: 0, pageSize: PAGE_SIZE });
          }}
        />
      </div>
      <div className="overflow-x-auto">
        <table className="w-full text-left text-sm">
          <caption className="sr-only">{caption}</caption>
          <thead>
            {table.getHeaderGroups().map((group) => (
              <tr key={group.id} className="border-b border-glass-border">
                {group.headers.map((header) => {
                  const sorted = header.column.getIsSorted();
                  return (
                    <th
                      key={header.id}
                      scope="col"
                      aria-sort={sorted === 'asc' ? 'ascending' : sorted === 'desc' ? 'descending' : 'none'}
                      className="px-3 py-2 font-medium text-muted-foreground"
                    >
                      <button
                        type="button"
                        onClick={header.column.getToggleSortingHandler()}
                        className="inline-flex items-center gap-1 rounded hover:text-foreground"
                      >
                        {flexRender(header.column.columnDef.header, header.getContext())}
                        {sorted === 'asc' ? <ArrowUp aria-hidden="true" className="size-3.5" /> : null}
                        {sorted === 'desc' ? <ArrowDown aria-hidden="true" className="size-3.5" /> : null}
                      </button>
                    </th>
                  );
                })}
              </tr>
            ))}
          </thead>
          <tbody>
            {table.getRowModel().rows.map((row) => (
              <tr key={row.id} className="border-b border-glass-border/60 align-top">
                {row.getVisibleCells().map((cell) => (
                  <td key={cell.id} className="px-3 py-2.5">
                    {flexRender(cell.column.columnDef.cell, cell.getContext())}
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {table.getRowModel().rows.length === 0 && filter !== '' ? (
        <p className="text-sm text-muted-foreground">No agent names match the filter.</p>
      ) : null}
      {matching > PAGE_SIZE ? (
        <nav aria-label="Agent pages" className="flex flex-wrap items-center justify-between gap-3 text-sm">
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
