import {
  createColumnHelper,
  flexRender,
  getCoreRowModel,
  getFilteredRowModel,
  getSortedRowModel,
  useReactTable,
  type SortingState,
} from '@tanstack/react-table';
import { ArrowDown, ArrowUp } from 'lucide-react';
import { useId, useMemo, useState } from 'react';

import { inputClass } from '@/features/settings/form-field';
import type { AgentSummary } from '@/features/ops/api';
import { cn } from '@/lib/utils';

import { durationSince, humanize } from './format';

const column = createColumnHelper<AgentSummary>();

function statusLabel(agent: AgentSummary): string {
  return agent.enabled ? humanize(agent.status) : 'Disabled';
}

/** The table's columns; the version column marks drift against the pool's baseline version. */
function columnsFor(baselineVersion: string | null) {
  return [
    column.accessor('name', {
      header: 'Agent',
      cell: (cell) => <span className="font-medium">{cell.getValue()}</span>,
    }),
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
  ];
}

type AgentTableProps = {
  poolName: string;
  agents: AgentSummary[];
  baselineVersion: string | null;
};

/** One pool's agents: sortable by each column, filterable by name. */
export function AgentTable({ poolName, agents, baselineVersion }: AgentTableProps) {
  const filterId = useId();
  const [sorting, setSorting] = useState<SortingState>([{ id: 'name', desc: false }]);
  const [filter, setFilter] = useState('');
  // Stable between renders: TanStack Table recomputes its filtered rows whenever this changes, so a
  // new array on every render made it recompute (and re-render) without end.
  const columnFilters = useMemo(() => [{ id: 'name', value: filter }], [filter]);

  const columns = useMemo(() => columnsFor(baselineVersion), [baselineVersion]);

  // TanStack Table 8 returns functions React's compiler cannot memoize, so the compiler would skip this
  // component. The app does not use the compiler at build time, so this changes nothing at run time.
  // eslint-disable-next-line react-hooks/incompatible-library
  const table = useReactTable({
    data: agents,
    columns,
    state: { sorting, columnFilters },
    onSortingChange: setSorting,
    getCoreRowModel: getCoreRowModel(),
    getSortedRowModel: getSortedRowModel(),
    getFilteredRowModel: getFilteredRowModel(),
    // There is no pagination; without this, every filter recompute queues a page reset and a re-render.
    autoResetPageIndex: false,
  });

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
          }}
        />
      </div>
      <div className="overflow-x-auto">
        <table className="w-full text-left text-sm">
          <caption className="sr-only">{`${poolName} agents`}</caption>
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
    </div>
  );
}
