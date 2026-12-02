import {
  ChevronDown,
  ChevronRight,
  ClipboardList,
  Database,
  Layers,
  LoaderCircle,
  ScanSearch,
} from 'lucide-react';
import { Fragment, useMemo, useState } from 'react';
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
import { themeColor } from '@/lib/charts';
import { Chart, useThemeValues } from '@/lib/charts/chart';
import { sortRows, useTableSort } from '@/lib/table-sort';
import { useSearchValue } from '@/lib/use-search-value';
import { cn } from '@/lib/utils';

import { useWorkItems, type CategoryCount, type TypeCounts, type WorkItemsResponse } from './api';
import { categoryLook, knownCategories } from './categories';
import { mergeTypes, orderCategories } from './merge';
import { typeChartOptions } from './type-chart-options';

const title = 'Work items';
const summary = 'Work item statistics per project.';

const number = new Intl.NumberFormat();

/**
 * Work item counts (F-040) for the connection chosen in the header, for any process: totals per state
 * category, a stacked bar per type with a table view and each type's detailed states, and a project filter
 * kept in the address. Until the first full scan has finished, the page says the numbers are partial.
 */
export function WorkItemsPage() {
  const user = useCurrentUser();
  const { connections, current } = useSelectedConnection();
  const collectionFilter = useCollectionFilter();
  const [project, setProject] = useSearchValue('project');
  const counts = useWorkItems(current?.id, project, collectionFilter.collection);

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
      return <Loading label="Loading work items" />;
    }
    if (connections.isError) {
      return (
        <ErrorPanel message="Connections could not be loaded." onRetry={() => void connections.refetch()} />
      );
    }
    if (current === undefined) {
      return (
        <EmptyState icon={ClipboardList} title="No Azure DevOps connection yet">
          {isAdmin(user.data) ? (
            <p>
              Work item counts appear here once a connection is added.{' '}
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
    if (counts.isPending) {
      return <Loading label="Loading work items" />;
    }
    if (counts.isError) {
      return (
        <ErrorPanel message="Work item counts could not be loaded." onRetry={() => void counts.refetch()} />
      );
    }
    return <Board data={counts.data} project={project} onProject={setProject} />;
  }
}

function Board({
  data,
  project,
  onProject,
}: {
  data: WorkItemsResponse;
  project: string;
  onProject: (project: string) => void;
}) {
  const neverCollected = data.freshness.every((freshness) => freshness.asOf === null);
  const projects =
    project !== '' && !data.projectNames.includes(project)
      ? [...data.projectNames, project]
      : data.projectNames;
  const types = useMemo(() => mergeTypes(data.projects), [data.projects]);

  return (
    <div className="flex min-w-0 flex-col gap-6">
      <StaleBanner freshness={data.freshness} />
      {neverCollected ? (
        <NotCollected icon={ClipboardList}>
          <p>
            The collector counts this connection&apos;s work items every 15 minutes. They appear here after
            its first run.
          </p>
        </NotCollected>
      ) : (
        <>
          <div className="flex flex-wrap items-center justify-between gap-3">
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
            <SourceNote data={data} />
          </div>
          {data.complete ? null : (
            <div
              role="status"
              className="flex items-start gap-3 rounded-lg border border-accent/40 bg-accent/10 px-4 py-3 text-sm"
            >
              <LoaderCircle
                aria-hidden="true"
                className="mt-0.5 size-4 shrink-0 text-accent motion-safe:animate-spin"
              />
              <p>
                {`Counting work items… ${number.format(data.scanned)} read so far. `}
                The totals are partial until the first full count finishes.
              </p>
            </div>
          )}
          {data.total === 0 && data.complete ? (
            <EmptyState icon={ClipboardList} title="No work items">
              <p>
                {project === ''
                  ? 'This connection has no work items yet.'
                  : `${project} has no work items yet.`}
              </p>
            </EmptyState>
          ) : (
            <>
              <CategoryTiles categories={data.categories} total={data.total} />
              <TypesCard types={types} scope={project === '' ? 'all projects' : project} />
            </>
          )}
        </>
      )}
    </div>
  );
}

const sourceLabel: Record<string, string> = {
  analytics: 'Counted by Analytics',
  wiql: 'Counted by work item scan',
};

/**
 * Where the counts came from (F-044): Analytics (one query per project, on the server) or the work item scan.
 * When the projects shown differ, it says which projects each source counted.
 */
function SourceNote({ data }: { data: WorkItemsResponse }) {
  if (data.source === null) {
    return null;
  }
  const mixed = data.source === 'mixed';
  const Icon = mixed ? Layers : data.source === 'analytics' ? Database : ScanSearch;
  const text = mixed
    ? Object.entries(sourceLabel)
        .map(([source, label]) => {
          const names = data.projects.filter((item) => item.source === source).map((item) => item.project);
          return names.length === 0 ? null : `${label}: ${names.join(', ')}.`;
        })
        .filter((part): part is string => part !== null)
        .join(' ')
    : (sourceLabel[data.source] ?? `Counted by ${data.source}`);
  return (
    <p
      role="note"
      aria-label="Where the counts came from"
      className="flex items-center gap-1.5 text-sm text-muted-foreground"
    >
      <Icon aria-hidden="true" className="size-4 shrink-0" />
      <span>{text}</span>
    </p>
  );
}

/** One tile per category: the five known ones always, then any other the server sent. */
function CategoryTiles({ categories, total }: { categories: CategoryCount[]; total: number }) {
  const shown = orderCategories([
    ...knownCategories.map((category) => ({
      category,
      count: categories.find((c) => c.category === category)?.count ?? 0,
    })),
    ...categories.filter((c) => !(knownCategories as readonly string[]).includes(c.category)),
  ]);
  return (
    <section aria-label="By category" className="grid grid-cols-2 gap-4 sm:grid-cols-3 lg:grid-cols-6">
      <Tile label="All" value={total} swatch={null} />
      {shown.map((category) => {
        const look = categoryLook(category.category);
        const Icon = look.icon;
        return (
          <Tile
            key={category.category}
            label={look.label}
            value={category.count}
            swatch={look.swatch}
            icon={
              <Icon
                aria-hidden="true"
                className={cn('size-5 text-muted-foreground', category.count > 0 && look.motion)}
              />
            }
          />
        );
      })}
    </section>
  );
}

function Tile({
  label,
  value,
  swatch,
  icon,
}: {
  label: string;
  value: number;
  swatch: string | null;
  icon?: React.ReactNode;
}) {
  return (
    <GlassCard>
      <div role="group" aria-label={label} className="flex flex-col gap-2 p-4">
        <p className="flex items-center justify-between gap-2 text-sm text-muted-foreground">
          <span className="flex items-center gap-2">
            {swatch === null ? null : (
              <span aria-hidden="true" className={cn('size-2.5 rounded-full', swatch)} />
            )}
            {label}
          </span>
          {icon}
        </p>
        <p className="text-2xl font-semibold tabular-nums">{number.format(value)}</p>
      </div>
    </GlassCard>
  );
}

function readSurface(): string {
  return themeColor('--ap-surface', '#ffffff');
}

function TypesCard({ types, scope }: { types: TypeCounts[]; scope: string }) {
  const [asTable, setAsTable] = useState(false);
  const surface = useThemeValues(readSurface);
  const options = useMemo(
    () =>
      typeChartOptions(
        types,
        (category) => themeColor(categoryLook(category).token, categoryLook(category).fallback),
        surface,
      ),
    [types, surface],
  );
  const total = types.reduce((sum, type) => sum + type.total, 0);
  const label = `Work items by type and state category for ${scope}: ${number.format(total)} work items across ${String(types.length)} types`;

  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="by-type" className="flex min-w-0 flex-col gap-4 p-6">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h2 id="by-type" className="text-lg font-semibold">
            By type
          </h2>
          <Button
            size="sm"
            variant="outline"
            onClick={() => {
              setAsTable(!asTable);
            }}
          >
            {asTable ? 'Show as chart' : 'Show as table'}
          </Button>
        </div>
        {asTable ? (
          <TypesTable types={types} />
        ) : (
          <Chart options={options} label={label} height={Math.max(160, 48 + types.length * 40)} />
        )}
      </section>
    </GlassCard>
  );
}

/** Every type with its total and per-category counts; a type opens to show its detailed states. */
function TypesTable({ types }: { types: TypeCounts[] }) {
  const [open, setOpen] = useState<Set<string>>(new Set());
  const categories = orderCategories(
    [...new Set(types.flatMap((type) => type.categories.map((c) => c.category)))].map((category) => ({
      category,
      count: 0,
    })),
  ).map((c) => c.category);
  // Each category's column goes by its name, so a sort keeps its column when the categories change.
  const { sort, toggle, ariaSort } = useTableSort('types', ['type', 'total', ...categories]);
  const rows = sortRows(types, sort, (type, column) => {
    if (column === 'type') {
      return type.type;
    }
    if (column === 'total') {
      return type.total;
    }
    return type.categories.find((c) => c.category === column)?.count ?? 0;
  });

  return (
    <div className="min-w-0 overflow-x-auto">
      <table className="w-full text-left text-sm">
        <caption className="sr-only">Work items by type and state category</caption>
        <thead>
          <tr className="border-b border-glass-border text-muted-foreground">
            <SortHeader
              sorted={ariaSort('type')}
              onToggle={() => {
                toggle('type');
              }}
            >
              Type
            </SortHeader>
            <SortHeader
              sorted={ariaSort('total')}
              onToggle={() => {
                toggle('total');
              }}
              align="right"
            >
              Total
            </SortHeader>
            {categories.map((category) => {
              return (
                <SortHeader
                  key={category}
                  sorted={ariaSort(category)}
                  onToggle={() => {
                    toggle(category);
                  }}
                  align="right"
                  className="whitespace-nowrap"
                >
                  {categoryLook(category).label}
                </SortHeader>
              );
            })}
          </tr>
        </thead>
        <tbody>
          {rows.map((type) => {
            const expanded = open.has(type.type);
            return (
              <Fragment key={type.type}>
                <tr className="border-b border-glass-border/60">
                  <th scope="row" className="px-3 py-2 text-left font-medium">
                    <button
                      type="button"
                      aria-expanded={expanded}
                      onClick={() => {
                        const next = new Set(open);
                        if (expanded) {
                          next.delete(type.type);
                        } else {
                          next.add(type.type);
                        }
                        setOpen(next);
                      }}
                      className="inline-flex items-center gap-1"
                    >
                      {expanded ? (
                        <ChevronDown aria-hidden="true" className="size-4" />
                      ) : (
                        <ChevronRight aria-hidden="true" className="size-4" />
                      )}
                      {type.type}
                    </button>
                  </th>
                  <td className="px-3 py-2 text-right tabular-nums">{number.format(type.total)}</td>
                  {categories.map((category) => (
                    <td key={category} className="px-3 py-2 text-right tabular-nums">
                      {number.format(type.categories.find((c) => c.category === category)?.count ?? 0)}
                    </td>
                  ))}
                </tr>
                {expanded ? (
                  <tr className="border-b border-glass-border/60 bg-glass">
                    <td colSpan={2 + categories.length} className="px-3 py-2">
                      <ul aria-label={`States of ${type.type}`} className="flex flex-wrap gap-x-6 gap-y-1">
                        {type.states.map((state) => (
                          <li key={`${state.category}/${state.state}`} className="flex items-center gap-2">
                            <span
                              aria-hidden="true"
                              className={cn('size-2 rounded-full', categoryLook(state.category).swatch)}
                            />
                            <span>{state.state}</span>
                            <span className="text-muted-foreground">{`(${categoryLook(state.category).label})`}</span>
                            <span className="tabular-nums">{number.format(state.count)}</span>
                          </li>
                        ))}
                      </ul>
                    </td>
                  </tr>
                ) : null}
              </Fragment>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}
