import { CalendarDays, Clock, ExternalLink, Lock, Users } from 'lucide-react';
import { useMemo, useState, type ReactNode } from 'react';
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
import { themeColor } from '@/lib/charts';
import { Chart, useThemeValues } from '@/lib/charts/chart';
import { sortRows, useTableSort } from '@/lib/table-sort';
import { useSearchValue } from '@/lib/use-search-value';
import { cn } from '@/lib/utils';

import {
  kindLabel,
  usageWindows,
  useUsage,
  useUsagePeople,
  type UsageFilters,
  type UsagePeople,
  type UsageResponse,
  type UsageWindow,
} from './api';
import { dayChartOptions } from './day-chart-options';

const title = 'Usage';
const summary = 'Who uses Azure DevOps, and how much.';

const windowLabel: Record<UsageWindow, string> = { '7d': 'Last 7 days', '30d': 'Last 30 days' };
const number = new Intl.NumberFormat();

/**
 * Who was active (F-050) for the connection chosen in the header: people active in the last 24 hours, 7 days, and
 * 30 days, the busiest hour, people per day with a table view, and each kind of activity. Admins also see each person
 * and a link to the server's own activity log; others see counts only, and their browser never asks for names. The
 * window and project are kept in the address.
 */
export function UsagePage() {
  const user = useCurrentUser();
  const admin = isAdmin(user.data);
  const { connections, current } = useSelectedConnection();
  const collectionFilter = useCollectionFilter();
  const [windowValue, setWindow] = useSearchValue('window');
  const [project, setProject] = useSearchValue('project');
  // Only values the endpoint accepts reach it: anything else in the address falls back to the default.
  const window: UsageWindow = (usageWindows as readonly string[]).includes(windowValue)
    ? (windowValue as UsageWindow)
    : '7d';
  const filters = { window, project };
  const usage = useUsage(current?.id, filters, collectionFilter.collection);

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
      return <Loading label="Loading usage" />;
    }
    if (connections.isError) {
      return (
        <ErrorPanel message="Connections could not be loaded." onRetry={() => void connections.refetch()} />
      );
    }
    if (current === undefined) {
      return (
        <EmptyState icon={Users} title="No Azure DevOps connection yet">
          {admin ? (
            <p>
              Usage appears here once a connection is added.{' '}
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
    if (usage.isPending) {
      return <Loading label="Loading usage" />;
    }
    if (usage.isError) {
      return <ErrorPanel message="Usage could not be loaded." onRetry={() => void usage.refetch()} />;
    }
    return (
      <Board
        data={usage.data}
        connectionId={current.id}
        filters={filters}
        admin={admin}
        onWindow={(next) => {
          setWindow(next === '7d' ? '' : next);
        }}
        onProject={setProject}
      />
    );
  }
}

type BoardProps = {
  data: UsageResponse;
  connectionId: string;
  filters: UsageFilters;
  admin: boolean;
  onWindow: (window: UsageWindow) => void;
  onProject: (project: string) => void;
};

function Board({ data, connectionId, filters, admin, onWindow, onProject }: BoardProps) {
  const neverCollected = data.freshness.every((freshness) => freshness.asOf === null);
  const nobody = data.activeLast30Days === 0 && data.days.every((day) => day.people === 0);
  const projects =
    filters.project !== '' && !data.projects.includes(filters.project)
      ? [...data.projects, filters.project]
      : data.projects;

  return (
    <div className="flex min-w-0 flex-col gap-6">
      <StaleBanner freshness={data.freshness} />
      {neverCollected ? (
        <NotCollected icon={Users}>
          <p>The collector reads who was active every 15 minutes. Usage appears here after its first run.</p>
        </NotCollected>
      ) : (
        <>
          <div className="flex flex-wrap items-center gap-4">
            <div
              role="group"
              aria-label="Time window"
              className="inline-flex rounded-md border border-control-border p-0.5"
            >
              {usageWindows.map((option) => (
                <button
                  key={option}
                  type="button"
                  aria-pressed={option === filters.window}
                  onClick={() => {
                    onWindow(option);
                  }}
                  className={cn(
                    'rounded px-3 py-1 text-sm',
                    option === filters.window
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
                value={filters.project}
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
          </div>
          <p className="text-sm text-muted-foreground">
            Counts people who changed a work item, requested a build, opened a pull request, or pushed code.
            People who only browsed are not counted.
          </p>
          {nobody ? (
            <EmptyState icon={Users} title="No activity">
              <p>
                Nobody changed work items, requested builds, opened pull requests, or pushed code in the last
                30 days.
              </p>
            </EmptyState>
          ) : (
            <>
              <SummaryTiles data={data} />
              <DaysCard data={data} window={filters.window} />
              <KindsCard data={data} />
              {admin ? (
                <PeopleCard connectionId={connectionId} filters={filters} />
              ) : (
                <p className="inline-flex items-center gap-2 text-sm text-muted-foreground">
                  <Lock aria-hidden="true" className="size-4" />
                  Names are shown to administrators only.
                </p>
              )}
            </>
          )}
        </>
      )}
    </div>
  );
}

function SummaryTiles({ data }: { data: UsageResponse }) {
  const busiest = data.busiestHour;
  return (
    <section aria-label="Summary" className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
      <Tile
        label="Last 24 hours"
        value={number.format(data.activeLast24Hours)}
        note="people active"
        icon={<Users aria-hidden="true" className="size-5 text-accent" />}
      />
      <Tile
        label="Last 7 days"
        value={number.format(data.activeLast7Days)}
        note="people active"
        icon={<CalendarDays aria-hidden="true" className="size-5 text-muted-foreground" />}
      />
      <Tile
        label="Last 30 days"
        value={number.format(data.activeLast30Days)}
        note="people active"
        icon={<CalendarDays aria-hidden="true" className="size-5 text-muted-foreground" />}
      />
      <Tile
        label="Busiest hour"
        value={
          busiest === null
            ? '–'
            : new Date(busiest.start).toLocaleString(undefined, {
                weekday: 'short',
                hour: '2-digit',
                minute: '2-digit',
              })
        }
        note={
          busiest === null
            ? 'no activity'
            : `${number.format(busiest.people)} people · ${number.format(busiest.actions)} actions`
        }
        icon={<Clock aria-hidden="true" className="size-5 text-muted-foreground" />}
      />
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

function DaysCard({ data, window }: { data: UsageResponse; window: UsageWindow }) {
  const [asTable, setAsTable] = useState(false);
  const colors = useThemeValues(() => ({
    bar: themeColor('--app-chart-2', '#4c58d9'),
    text: themeColor('--ap-fg', '#14142b'),
    muted: themeColor('--app-muted-fg', '#5c5c76'),
    grid: themeColor('--app-glass-border', '#d9d9e3'),
    surface: themeColor('--ap-surface', '#ffffff'),
  }));
  const options = useMemo(() => dayChartOptions(data.days, colors), [data.days, colors]);
  const { sort, toggle, ariaSort } = useTableSort('usage-days', ['date', 'people']);
  const days = sortRows(data.days, sort, (day, column) => (column === 'people' ? day.people : day.date));
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="per-day" className="flex min-w-0 flex-col gap-4 p-6">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 id="per-day" className="text-lg font-semibold">
            Active people per day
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
              <caption className="sr-only">Active people per day</caption>
              <thead>
                <tr className="border-b border-glass-border">
                  <SortHeader
                    sorted={ariaSort('date')}
                    onToggle={() => {
                      toggle('date');
                    }}
                  >
                    Day
                  </SortHeader>
                  <SortHeader
                    sorted={ariaSort('people')}
                    onToggle={() => {
                      toggle('people');
                    }}
                  >
                    People
                  </SortHeader>
                </tr>
              </thead>
              <tbody>
                {days.map((day) => (
                  <tr key={day.date} className="border-b border-glass-border last:border-0">
                    <th scope="row" className="px-3 py-1.5 font-normal">
                      {day.date}
                    </th>
                    <td className="px-3 py-1.5 tabular-nums">{number.format(day.people)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : (
          <Chart
            options={options}
            label={`Active people per day in the ${windowLabel[window].toLowerCase()}`}
            height={220}
          />
        )}
      </section>
    </GlassCard>
  );
}

function KindsCard({ data }: { data: UsageResponse }) {
  const { sort, toggle, ariaSort } = useTableSort('usage-kinds', ['activity', 'people', 'actions']);
  const kinds = sortRows(data.kinds, sort, (kind, column) =>
    column === 'people'
      ? kind.people
      : column === 'actions'
        ? kind.actions
        : (kindLabel[kind.kind] ?? kind.kind),
  );
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="by-kind" className="flex min-w-0 flex-col gap-4 p-6">
        <h2 id="by-kind" className="text-lg font-semibold">
          By kind of activity
        </h2>
        <table className="w-full text-left text-sm">
          <caption className="sr-only">Active people by kind of activity</caption>
          <thead>
            <tr className="border-b border-glass-border">
              <SortHeader
                sorted={ariaSort('activity')}
                onToggle={() => {
                  toggle('activity');
                }}
              >
                Activity
              </SortHeader>
              <SortHeader
                sorted={ariaSort('people')}
                onToggle={() => {
                  toggle('people');
                }}
              >
                People
              </SortHeader>
              <SortHeader
                sorted={ariaSort('actions')}
                onToggle={() => {
                  toggle('actions');
                }}
              >
                Actions
              </SortHeader>
            </tr>
          </thead>
          <tbody>
            {kinds.map((kind) => (
              <tr key={kind.kind} className="border-b border-glass-border last:border-0">
                <th scope="row" className="px-3 py-1.5 font-normal">
                  {kindLabel[kind.kind] ?? kind.kind}
                </th>
                <td className="px-3 py-1.5 tabular-nums">{number.format(kind.people)}</td>
                <td className="px-3 py-1.5 tabular-nums">{number.format(kind.actions)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
    </GlassCard>
  );
}

function PeopleCard({ connectionId, filters }: { connectionId: string; filters: UsageFilters }) {
  const { collection } = useCollectionFilter();
  const people = useUsagePeople(connectionId, filters, collection);
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="people" className="flex min-w-0 flex-col gap-4 p-6">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 id="people" className="text-lg font-semibold">
            People
          </h2>
          {people.data === undefined ? null : (
            <Button asChild variant="outline" size="sm">
              <a href={people.data.activityLogUrl} target="_blank" rel="noopener noreferrer">
                Open the server&apos;s activity log
                <ExternalLink aria-hidden="true" className="size-3.5" />
                <span className="sr-only">(opens in a new tab)</span>
              </a>
            </Button>
          )}
        </div>
        <p className="text-sm text-muted-foreground">
          Shown to administrators only. The server&apos;s own activity log also lists people who only browsed,
          and the load per minute.
        </p>
        {people.isPending ? (
          <Loading label="Loading people" />
        ) : people.isError ? (
          <ErrorPanel message="People could not be loaded." onRetry={() => void people.refetch()} />
        ) : (
          <PeopleTable data={people.data} window={filters.window} />
        )}
      </section>
    </GlassCard>
  );
}

const PEOPLE_COLUMNS = [
  { id: 'name', label: 'Name' },
  { id: 'account', label: 'Account' },
  { id: 'workItems', label: 'Work items' },
  { id: 'builds', label: 'Builds' },
  { id: 'pullRequests', label: 'Pull requests' },
  { id: 'pushes', label: 'Pushes' },
  { id: 'total', label: 'Total' },
  { id: 'lastActive', label: 'Last active' },
] as const;

function PeopleTable({ data, window }: { data: UsagePeople; window: UsageWindow }) {
  const { sort, toggle, ariaSort } = useTableSort(
    'usage-people',
    PEOPLE_COLUMNS.map((column) => column.id),
  );
  const people = sortRows(data.people, sort, (person, column) => {
    switch (column) {
      case 'account':
        return person.account;
      case 'workItems':
        return person.byKind.workItem;
      case 'builds':
        return person.byKind.build;
      case 'pullRequests':
        return person.byKind.pullRequest;
      case 'pushes':
        return person.byKind.push;
      case 'total':
        return person.actions;
      case 'lastActive':
        return new Date(person.lastActive);
      default:
        return person.displayName;
    }
  });
  if (data.people.length === 0) {
    return <p className="text-sm text-muted-foreground">Nobody was active in this window.</p>;
  }
  return (
    <>
      {data.truncated ? (
        <p className="text-sm text-muted-foreground">Showing the 500 busiest people.</p>
      ) : null}
      <div className="max-h-[32rem] min-w-0 overflow-auto">
        <table className="w-full text-left text-sm">
          <caption className="sr-only">{`People active in the ${windowLabel[window].toLowerCase()}`}</caption>
          <thead>
            <tr className="border-b border-glass-border">
              {PEOPLE_COLUMNS.map((column) => (
                <SortHeader
                  key={column.id}
                  sorted={ariaSort(column.id)}
                  onToggle={() => {
                    toggle(column.id);
                  }}
                  className="whitespace-nowrap"
                >
                  {column.label}
                </SortHeader>
              ))}
            </tr>
          </thead>
          <tbody>
            {people.map((person) => (
              <tr key={person.account} className="border-b border-glass-border last:border-0">
                <th scope="row" className="break-words px-3 py-1.5 font-medium">
                  {person.displayName}
                </th>
                <td className="break-all px-3 py-1.5 text-muted-foreground">{person.account}</td>
                <td className="px-3 py-1.5 tabular-nums">{number.format(person.byKind.workItem)}</td>
                <td className="px-3 py-1.5 tabular-nums">{number.format(person.byKind.build)}</td>
                <td className="px-3 py-1.5 tabular-nums">{number.format(person.byKind.pullRequest)}</td>
                <td className="px-3 py-1.5 tabular-nums">{number.format(person.byKind.push)}</td>
                <td className="px-3 py-1.5 font-medium tabular-nums">{number.format(person.actions)}</td>
                <td className="whitespace-nowrap px-3 py-1.5">
                  <time dateTime={person.lastActive} title={new Date(person.lastActive).toLocaleString()}>
                    {`${durationSince(person.lastActive)} ago`}
                  </time>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </>
  );
}
