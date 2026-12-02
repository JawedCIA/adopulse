import {
  Activity,
  CircleCheck,
  CircleHelp,
  Gauge,
  Hourglass,
  OctagonX,
  ShieldAlert,
  TriangleAlert,
  type LucideIcon,
} from 'lucide-react';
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
import { FreshnessNote } from '@/features/ops/freshness';
import { themeColor } from '@/lib/charts';
import { Chart, useThemeValues } from '@/lib/charts/chart';
import { sortRows, useTableSort } from '@/lib/table-sort';
import { useSearchValue } from '@/lib/use-search-value';
import { cn } from '@/lib/utils';

import {
  areaName,
  formatMs,
  formatShare,
  platformWindows,
  usePlatformHealth,
  type PlatformHealth,
  type PlatformWindow,
} from './api';
import { bucketLabel, responseChartOptions } from './response-chart-options';

const title = 'Platform';
const summary = 'Health of the Azure DevOps Server itself.';

const windowLabel: Record<PlatformWindow, string> = {
  '1h': 'Last hour',
  '24h': 'Last 24 hours',
  '7d': 'Last 7 days',
};
const number = new Intl.NumberFormat();

type StatusLook = { word: string; icon: LucideIcon; className: string; ping: string | null };

// A word and an icon for every status, never color alone; live states move (under motion-safe only).
const statusLook: Record<PlatformHealth['status'], StatusLook> = {
  up: { word: 'Up', icon: CircleCheck, className: 'text-success', ping: 'bg-success' },
  degraded: {
    word: 'Degraded',
    icon: TriangleAlert,
    className: 'text-warning motion-safe:animate-pulse',
    ping: null,
  },
  down: {
    word: 'Down',
    icon: OctagonX,
    className: 'text-failure motion-safe:animate-pulse',
    ping: 'bg-failure',
  },
  unknown: { word: 'Unknown', icon: CircleHelp, className: 'text-muted-foreground', ping: null },
};

const stateLabel: Record<string, string> = {
  new: 'Being created',
  createPending: 'Queued for creation',
  deleting: 'Being deleted',
};

const probeLabel: Record<string, string> = {
  available: 'Available',
  notPermitted: 'Not permitted',
  notAvailable: 'Not available',
};

/**
 * Platform health (F-051) for the connection chosen in the header: how the server answers AdoPulse's own requests.
 * An Up, Degraded, or Down status with its reasons; availability, response time, errors, and throttling; response
 * time over the window with a table view; each API area; projects stuck being created or deleted; and the last
 * connection test. The window is kept in the address.
 */
export function PlatformPage() {
  const user = useCurrentUser();
  const { connections, current } = useSelectedConnection();
  const collectionFilter = useCollectionFilter();
  const [windowValue, setWindow] = useSearchValue('window');
  // Only values the endpoint accepts reach it: anything else in the address falls back to the default.
  const window: PlatformWindow = (platformWindows as readonly string[]).includes(windowValue)
    ? (windowValue as PlatformWindow)
    : '24h';
  const health = usePlatformHealth(current?.id, window, collectionFilter.collection);

  return (
    <div className="mx-auto min-w-0 max-w-6xl">
      <PageHeader title={title} summary={summary} actions={<CollectionFilter filter={collectionFilter} />} />
      {render()}
    </div>
  );

  function render() {
    if (connections.isPending) {
      return <Loading label="Loading platform health" />;
    }
    if (connections.isError) {
      return (
        <ErrorPanel message="Connections could not be loaded." onRetry={() => void connections.refetch()} />
      );
    }
    if (current === undefined) {
      return (
        <EmptyState icon={Activity} title="No Azure DevOps connection yet">
          {isAdmin(user.data) ? (
            <p>
              Server health appears here once a connection is added.{' '}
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
    if (health.isPending) {
      return <Loading label="Loading platform health" />;
    }
    if (health.isError) {
      return (
        <ErrorPanel message="Platform health could not be loaded." onRetry={() => void health.refetch()} />
      );
    }
    return (
      <Board
        data={health.data}
        window={window}
        onWindow={(next) => {
          setWindow(next === '24h' ? '' : next);
        }}
      />
    );
  }
}

function Board({
  data,
  window,
  onWindow,
}: {
  data: PlatformHealth;
  window: PlatformWindow;
  onWindow: (window: PlatformWindow) => void;
}) {
  const neverChecked = data.freshness.every((freshness) => freshness.asOf === null);
  return (
    <div className="flex min-w-0 flex-col gap-6">
      <FreshnessNote freshness={data.freshness} />
      <StaleBanner freshness={data.freshness} />
      {neverChecked ? (
        <NotCollected icon={Activity} verb="checked">
          <p>
            The collector checks this connection every minute once it has passed Test connection. Results
            appear here after its first check.
          </p>
        </NotCollected>
      ) : (
        <>
          <div className="flex flex-wrap items-center justify-between gap-4">
            <StatusBadge data={data} />
            <div
              role="group"
              aria-label="Time window"
              className="inline-flex rounded-md border border-control-border p-0.5"
            >
              {platformWindows.map((option) => (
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
          </div>
          {data.reasons.length === 0 ? null : (
            <ul aria-label="Why" className="flex flex-col gap-1 text-sm">
              {data.reasons.map((reason) => (
                <li key={reason} className="inline-flex items-center gap-2">
                  <TriangleAlert aria-hidden="true" className="size-4 shrink-0 text-warning" />
                  {reason}
                </li>
              ))}
            </ul>
          )}
          <SummaryTiles data={data} />
          <ResponseCard data={data} window={window} />
          <AreasCard data={data} />
          <div className="grid min-w-0 grid-cols-1 gap-6 lg:grid-cols-2">
            <StuckCard data={data} />
            <ProbeCard data={data} />
          </div>
        </>
      )}
    </div>
  );
}

function StatusBadge({ data }: { data: PlatformHealth }) {
  const look = statusLook[data.status];
  const Icon = look.icon;
  return (
    <div className="flex flex-wrap items-center gap-3">
      <span
        role="status"
        aria-label={`Server status: ${look.word}`}
        className="inline-flex items-center gap-2 rounded-full border border-glass-border bg-surface px-3 py-1 text-base font-semibold"
      >
        <span className="relative inline-flex size-5 items-center justify-center">
          {look.ping === null ? null : (
            <span
              aria-hidden="true"
              className={cn(
                'absolute inline-flex size-3 rounded-full opacity-60 motion-safe:animate-ping',
                look.ping,
              )}
            />
          )}
          <Icon aria-hidden="true" className={cn('relative size-5', look.className)} />
        </span>
        {look.word}
      </span>
      {data.lastContact === null ? null : (
        <span className="text-sm text-muted-foreground">
          Last answered{' '}
          <time dateTime={data.lastContact} title={new Date(data.lastContact).toLocaleString()}>
            {`${durationSince(data.lastContact)} ago`}
          </time>
        </span>
      )}
    </div>
  );
}

function SummaryTiles({ data }: { data: PlatformHealth }) {
  const { overall } = data;
  return (
    <section aria-label="Summary" className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
      <Tile
        label="Availability"
        value={formatShare(data.availability)}
        note={`${number.format(data.failedChecks)} of ${number.format(data.checks)} checks failed`}
        icon={<Activity aria-hidden="true" className="size-5 text-accent" />}
      />
      <Tile
        label="Response time (p95)"
        value={formatMs(overall.p95Ms)}
        note={`p50 ${formatMs(overall.p50Ms)} · longest ${formatMs(overall.maxMs)}`}
        icon={<Gauge aria-hidden="true" className="size-5 text-muted-foreground" />}
      />
      <Tile
        label="Error rate"
        value={formatShare(overall.requests === 0 ? null : overall.errorRate)}
        note={`${number.format(overall.errors)} of ${number.format(overall.requests)} requests`}
        icon={
          <ShieldAlert
            aria-hidden="true"
            className={cn('size-5', overall.errors > 0 ? 'text-failure' : 'text-muted-foreground')}
          />
        }
      />
      <Tile
        label="Throttled"
        value={number.format(overall.throttled)}
        note={[
          'requests asked to wait',
          ...(overall.circuitOpen > 0 ? [`${number.format(overall.circuitOpen)} paused by AdoPulse`] : []),
        ].join(' · ')}
        icon={
          <Hourglass
            aria-hidden="true"
            className={cn('size-5', overall.throttled > 0 ? 'text-warning' : 'text-muted-foreground')}
          />
        }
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

const RESPONSE_COLUMNS = [
  { id: 'from', label: 'From' },
  { id: 'p50', label: 'p50' },
  { id: 'p95', label: 'p95' },
  { id: 'requests', label: 'Requests' },
  { id: 'failed', label: 'Failed' },
  { id: 'availability', label: 'Availability' },
] as const;

function ResponseCard({ data, window }: { data: PlatformHealth; window: PlatformWindow }) {
  const [asTable, setAsTable] = useState(false);
  const colors = useThemeValues(() => ({
    p50: themeColor('--app-chart-2', '#4c58d9'),
    p95: themeColor('--app-chart-1', '#0f9488'),
    text: themeColor('--ap-fg', '#14142b'),
    muted: themeColor('--app-muted-fg', '#5c5c76'),
    grid: themeColor('--app-glass-border', '#d9d9e3'),
    surface: themeColor('--ap-surface', '#ffffff'),
  }));
  const withDate = window === '7d';
  const options = useMemo(
    () => responseChartOptions(data.timeline, colors, withDate),
    [data.timeline, colors, withDate],
  );
  const { sort, toggle, ariaSort } = useTableSort(
    'response',
    RESPONSE_COLUMNS.map((column) => column.id),
  );
  const timeline = sortRows(data.timeline, sort, (point, column) => {
    switch (column) {
      case 'p50':
        return point.p50Ms;
      case 'p95':
        return point.p95Ms;
      case 'requests':
        return point.requests;
      case 'failed':
        return point.errors;
      case 'availability':
        return point.availability;
      default:
        return new Date(point.start);
    }
  });
  const label = `Response time in the ${windowLabel[window].toLowerCase()}: p50 ${formatMs(data.overall.p50Ms)}, p95 ${formatMs(data.overall.p95Ms)}`;
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="response-time" className="flex min-w-0 flex-col gap-4 p-6">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 id="response-time" className="text-lg font-semibold">
            Response time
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
          <div className="max-h-96 min-w-0 overflow-auto">
            <table className="w-full text-left text-sm">
              <caption className="sr-only">Response time per interval</caption>
              <thead>
                <tr className="border-b border-glass-border">
                  {RESPONSE_COLUMNS.map((column) => (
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
                {timeline.map((point) => (
                  <tr key={point.start} className="border-b border-glass-border last:border-0">
                    <th scope="row" className="whitespace-nowrap px-3 py-1.5 font-normal">
                      {bucketLabel(point.start, withDate)}
                    </th>
                    <td className="px-3 py-1.5 tabular-nums">{formatMs(point.p50Ms)}</td>
                    <td className="px-3 py-1.5 tabular-nums">{formatMs(point.p95Ms)}</td>
                    <td className="px-3 py-1.5 tabular-nums">{number.format(point.requests)}</td>
                    <td className="px-3 py-1.5 tabular-nums">{number.format(point.errors)}</td>
                    <td className="px-3 py-1.5 tabular-nums">{formatShare(point.availability)}</td>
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

const AREA_COLUMNS = [
  { id: 'area', label: 'Area' },
  { id: 'requests', label: 'Requests' },
  { id: 'failed', label: 'Failed' },
  { id: 'throttled', label: 'Throttled' },
  { id: 'p50', label: 'p50' },
  { id: 'p95', label: 'p95' },
  { id: 'longest', label: 'Longest' },
] as const;

function AreasCard({ data }: { data: PlatformHealth }) {
  const { sort, toggle, ariaSort } = useTableSort(
    'areas',
    AREA_COLUMNS.map((column) => column.id),
  );
  const areas = sortRows(data.areas, sort, (area, column) => {
    switch (column) {
      case 'requests':
        return area.requests;
      case 'failed':
        return area.errors;
      case 'throttled':
        return area.throttled;
      case 'p50':
        return area.p50Ms;
      case 'p95':
        return area.p95Ms;
      case 'longest':
        return area.maxMs;
      default:
        return areaName(area.area);
    }
  });
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="by-area" className="flex min-w-0 flex-col gap-4 p-6">
        <h2 id="by-area" className="text-lg font-semibold">
          By API area
        </h2>
        {data.areas.length === 0 ? (
          <p className="text-sm text-muted-foreground">No requests were sent in this window.</p>
        ) : (
          <div className="min-w-0 overflow-x-auto">
            <table className="w-full text-left text-sm">
              <caption className="sr-only">Requests per API area</caption>
              <thead>
                <tr className="border-b border-glass-border">
                  {AREA_COLUMNS.map((column) => (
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
                {areas.map((area) => (
                  <tr key={area.area} className="border-b border-glass-border last:border-0">
                    <th scope="row" className="px-3 py-1.5 font-normal">
                      {areaName(area.area)}
                    </th>
                    <td className="px-3 py-1.5 tabular-nums">{number.format(area.requests)}</td>
                    <td
                      className={cn(
                        'px-3 py-1.5 tabular-nums',
                        area.errors > 0 && 'font-medium text-failure',
                      )}
                    >
                      {`${number.format(area.errors)} (${formatShare(area.errorRate)})`}
                    </td>
                    <td className="px-3 py-1.5 tabular-nums">{number.format(area.throttled)}</td>
                    <td className="px-3 py-1.5 tabular-nums">{formatMs(area.p50Ms)}</td>
                    <td className="px-3 py-1.5 tabular-nums">{formatMs(area.p95Ms)}</td>
                    <td className="px-3 py-1.5 tabular-nums">{formatMs(area.maxMs)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </GlassCard>
  );
}

const STUCK_COLUMNS = [
  { id: 'project', label: 'Project' },
  { id: 'collection', label: 'Collection' },
  { id: 'state', label: 'State' },
  { id: 'lastUpdated', label: 'Last updated' },
] as const;

function StuckCard({ data }: { data: PlatformHealth }) {
  const { sort, toggle, ariaSort } = useTableSort(
    'stuck',
    STUCK_COLUMNS.map((column) => column.id),
  );
  const stuck = sortRows(data.stuckProjects, sort, (project, column) => {
    switch (column) {
      case 'collection':
        return project.collection;
      case 'state':
        return stateLabel[project.state] ?? project.state;
      case 'lastUpdated':
        return new Date(project.lastUpdateTime);
      default:
        return project.name;
    }
  });
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="stuck-projects" className="flex min-w-0 flex-col gap-4 p-6">
        <h2 id="stuck-projects" className="text-lg font-semibold">
          Stuck projects
        </h2>
        {data.stuckProjects.length === 0 ? (
          <p className="inline-flex items-center gap-2 text-sm text-muted-foreground">
            <CircleCheck aria-hidden="true" className="size-4 text-success" />
            No projects are stuck being created or deleted.
          </p>
        ) : (
          <div className="min-w-0 overflow-x-auto">
            <table className="w-full text-left text-sm">
              <caption className="sr-only">Projects stuck being created or deleted</caption>
              <thead>
                <tr className="border-b border-glass-border">
                  {STUCK_COLUMNS.map((column) => (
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
                {stuck.map((project) => (
                  <tr
                    key={`${project.collection}/${project.name}`}
                    className="border-b border-glass-border last:border-0"
                  >
                    <td className="break-words px-3 py-1.5 font-medium">{project.name}</td>
                    <td className="px-3 py-1.5">{project.collection}</td>
                    <td className="whitespace-nowrap px-3 py-1.5">
                      <span className="inline-flex items-center gap-1.5">
                        <Hourglass
                          aria-hidden="true"
                          className="size-3.5 text-warning motion-safe:animate-pulse"
                        />
                        {stateLabel[project.state] ?? project.state}
                      </span>
                    </td>
                    <td className="whitespace-nowrap px-3 py-1.5">
                      <time
                        dateTime={project.lastUpdateTime}
                        title={new Date(project.lastUpdateTime).toLocaleString()}
                      >
                        {`${durationSince(project.lastUpdateTime)} ago`}
                      </time>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </GlassCard>
  );
}

function ProbeCard({ data }: { data: PlatformHealth }) {
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="last-test" className="flex min-w-0 flex-col gap-4 p-6">
        <h2 id="last-test" className="text-lg font-semibold">
          Last connection test
        </h2>
        {data.probedAt === null ? (
          <p className="text-sm text-muted-foreground">This connection has not been tested yet.</p>
        ) : (
          <>
            <p className="text-sm text-muted-foreground">
              <time dateTime={data.probedAt} title={new Date(data.probedAt).toLocaleString()}>
                {`${durationSince(data.probedAt)} ago`}
              </time>
            </p>
            <ul className="grid grid-cols-1 gap-1.5 text-sm sm:grid-cols-2">
              {data.probeAreas.map((area) => (
                <li key={area.area} className="flex items-center justify-between gap-2">
                  <span>
                    {areaName(
                      area.area === 'distributedTask'
                        ? 'distributedtask'
                        : area.area === 'workItems'
                          ? 'wit'
                          : area.area,
                    )}
                  </span>
                  <span
                    className={cn(
                      'inline-flex items-center gap-1',
                      area.status === 'available' ? 'text-success' : 'text-muted-foreground',
                    )}
                  >
                    {area.status === 'available' ? (
                      <CircleCheck aria-hidden="true" className="size-3.5" />
                    ) : (
                      <CircleHelp aria-hidden="true" className="size-3.5" />
                    )}
                    {probeLabel[area.status] ?? area.status}
                  </span>
                </li>
              ))}
            </ul>
          </>
        )}
      </section>
    </GlassCard>
  );
}
