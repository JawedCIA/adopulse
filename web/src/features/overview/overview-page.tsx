import {
  Activity,
  CircleCheck,
  CircleHelp,
  CircleX,
  GitPullRequest,
  LayoutDashboard,
  ListOrdered,
  MonitorPlay,
  Rocket,
  Server,
  ShieldAlert,
  TriangleAlert,
  Workflow,
  type LucideIcon,
} from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { Link } from 'react-router';

import { PageHeader } from '@/app/page-header';
import { EmptyState } from '@/components/empty-state';
import { Button } from '@/components/ui/button';
import { HelpTip } from '@/components/help-tip';
import { GlassCard } from '@/components/ui/glass-card';
import { durationSince } from '@/features/agents/format';
import { isAdmin, useCurrentUser } from '@/features/auth/current-user';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { useCollectorStatus } from '@/features/collector/api';
import { ErrorPanel, Loading, StaleBanner } from '@/features/ops/board-states';
import { UpdatedAgo, worstWarning, type FreshnessWarning } from '@/features/ops/freshness';
import { overviewCheckHelp, overviewHelp, type HelpEntry } from '@/features/help/help-text';
import { formatRate } from '@/features/trends/api';
import { cn } from '@/lib/utils';

import {
  useOverview,
  useTimeline,
  type OverviewCheck,
  type OverviewResponse,
  type StageStatus,
  type TimelinePoint,
} from './api';
import { dotsFor } from './flow-dots';
import { InventoryBand } from './inventory-band';
import { HourTrend, LiveSection, useTimelineColors } from './live-section';

const title = 'Overview';
const summary = 'The state of your Azure DevOps platform at a glance.';

const asOfText = (asOf: string | null) =>
  asOf === null ? 'no data yet' : `as of ${durationSince(asOf)} ago`;
const minutes = (seconds: number | null) =>
  seconds === null
    ? '–'
    : `${new Intl.NumberFormat('en', { maximumFractionDigits: 1 }).format(seconds / 60)} min`;

/**
 * The Overview (F-037) for the connection chosen in the header: the flow Queue → Agents → Running → Results with
 * live counts and moving dots that follow the activity, KPI tiles, the health checklist, and the System layer chips.
 */
export function OverviewPage() {
  const user = useCurrentUser();
  const admin = isAdmin(user.data);
  const { connections, current } = useSelectedConnection();
  const overview = useOverview(current?.id);
  const timeline = useTimeline(current?.id);

  return (
    <div className="mx-auto min-w-0 max-w-6xl">
      <PageHeader
        title={title}
        summary={summary}
        actions={
          <Link
            to="/wall"
            className="inline-flex items-center gap-2 rounded-md border border-control-border px-3 py-1.5 text-sm font-medium hover:text-accent focus-visible:outline-2 focus-visible:outline-accent"
          >
            <MonitorPlay aria-hidden="true" className="size-4" />
            Wall mode
          </Link>
        }
      />
      {render()}
    </div>
  );

  function render() {
    if (connections.isPending) {
      return <Loading label="Loading the overview" />;
    }
    if (connections.isError) {
      return (
        <ErrorPanel message="Connections could not be loaded." onRetry={() => void connections.refetch()} />
      );
    }
    if (current === undefined) {
      return (
        <EmptyState icon={LayoutDashboard} title="No Azure DevOps connection yet">
          {admin ? (
            <p>
              The overview appears here once a connection is added.{' '}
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
    if (overview.isPending) {
      return <Loading label="Loading the overview" />;
    }
    if (overview.isError) {
      return (
        <ErrorPanel message="The overview could not be loaded." onRetry={() => void overview.refetch()} />
      );
    }
    const data = overview.data;
    const stages = [data.queue, data.agents, data.running, data.results];
    if (stages.every((stage) => stage.status === 'notCollected')) {
      return (
        <EmptyState icon={LayoutDashboard} title="Not collected yet">
          <p>
            The collector reads agents, the queue, and pipeline runs every few seconds. The overview appears
            here after its first runs.
          </p>
        </EmptyState>
      );
    }
    return (
      <div className="flex min-w-0 flex-col gap-6">
        <StaleBanner freshness={data.freshness} />
        <KpiTiles data={data} points={timeline.data?.points ?? []} />
        {/* The platform inventory (F-076), after the key figures by the user's choice. */}
        <InventoryBand connectionId={data.connectionId} />
        <LiveSection timeline={timeline} />
        <Flow data={data} />
        <div className="grid min-w-0 grid-cols-1 gap-6 lg:grid-cols-2">
          <HealthChecklist checks={data.checks} />
          <SystemLayer data={data} />
        </div>
      </div>
    );
  }
}

function Tile({
  label,
  value,
  note,
  icon,
  trend,
  help,
}: {
  label: string;
  value: string;
  note: string;
  icon: ReactNode;
  trend?: ReactNode;
  help: HelpEntry;
}) {
  return (
    <GlassCard>
      <div role="group" aria-label={label} className="flex flex-col gap-1 p-4">
        <div className="flex items-center justify-between gap-2 text-sm text-muted-foreground">
          <span className="flex items-center gap-1">
            {label}
            <HelpTip name={help.name}>{help.text}</HelpTip>
          </span>
          {icon}
        </div>
        <p className="text-2xl font-semibold tabular-nums">{value}</p>
        <p className="text-xs text-muted-foreground">{note}</p>
        {trend}
      </div>
    </GlassCard>
  );
}

function KpiTiles({ data, points }: { data: OverviewResponse; points: TimelinePoint[] }) {
  const { results, queue, agents } = data;
  const usage = agents.online === 0 ? null : agents.busy / agents.online;
  const colors = useTimelineColors();
  // Each tile's last hour, a value per minute (F-070).
  const rate = points.map((point) =>
    point.succeeded === null || point.failed === null || point.succeeded + point.failed === 0
      ? null
      : point.succeeded / (point.succeeded + point.failed),
  );
  const wait = points.map((point) => (point.p95WaitSeconds === null ? null : point.p95WaitSeconds / 60));
  const busy = points.map((point) =>
    point.busy === null || point.idle === null || point.busy + point.idle === 0
      ? null
      : point.busy / (point.busy + point.idle),
  );
  const failedPerMinute = points.map((point) => point.failed);
  const minuteList = points.map((point) => point.minute);
  return (
    <section aria-label="Key figures" className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
      <Tile
        label="Success rate (24 h)"
        help={overviewHelp.successRate}
        value={formatRate(results.successRate24h)}
        note={`${String(results.finished24h)} finished runs · ${asOfText(results.asOf)}`}
        icon={<CircleCheck aria-hidden="true" className="size-5 text-muted-foreground" />}
        trend={
          <HourTrend
            minutes={minuteList}
            values={rate}
            format={(value) => formatRate(value)}
            label="Success rate"
            color={colors.succeeded}
          />
        }
      />
      <Tile
        label="p95 wait (1 h)"
        help={overviewHelp.p95Wait}
        value={minutes(queue.p95WaitSeconds)}
        note={asOfText(queue.asOf)}
        icon={<ListOrdered aria-hidden="true" className="size-5 text-muted-foreground" />}
        trend={
          <HourTrend
            minutes={minuteList}
            values={wait}
            format={(value) => minutes(value * 60)}
            label="p95 wait"
            color={colors.wait}
          />
        }
      />
      <Tile
        label="Agent usage"
        help={overviewHelp.agentUsage}
        value={usage === null ? '–' : formatRate(usage)}
        note={`${String(agents.busy)} busy of ${String(agents.online)} online · ${asOfText(agents.asOf)}`}
        icon={<Server aria-hidden="true" className="size-5 text-muted-foreground" />}
        trend={
          <HourTrend
            minutes={minuteList}
            values={busy}
            format={(value) => formatRate(value)}
            label="Agent usage"
            color={colors.busy}
          />
        }
      />
      <Tile
        label="Failed runs (24 h)"
        help={overviewHelp.failedRuns}
        value={results.status === 'ready' ? String(results.failed24h) : '–'}
        note={asOfText(results.asOf)}
        icon={
          <ShieldAlert
            aria-hidden="true"
            className={cn('size-5', results.failed24h > 0 ? 'text-failure' : 'text-muted-foreground')}
          />
        }
        trend={
          <HourTrend
            minutes={minuteList}
            values={failedPerMinute}
            format={(value) =>
              `${new Intl.NumberFormat('en', { maximumFractionDigits: 1 }).format(value)} a minute`
            }
            label="Failed runs"
            color={colors.failed}
          />
        }
      />
    </section>
  );
}

type Health = 'ok' | 'warning' | 'unknown';

type StageView = {
  name: string;
  to: string;
  icon: LucideIcon;
  status: StageStatus;
  health: Health;
  count: string;
  detail: string;
  asOf: string | null;
  /** The collector job that feeds the stage (F-034), for its late or failing warning. */
  job: string;
  help: HelpEntry;
};

function healthOf(checks: OverviewCheck[], id: string): Health {
  return checks.find((check) => check.id === id)?.status ?? 'unknown';
}

function stagesOf(data: OverviewResponse): StageView[] {
  const { queue, agents, running, results, checks } = data;
  return [
    {
      name: 'Queue',
      to: '/queue',
      icon: ListOrdered,
      status: queue.status,
      health: healthOf(checks, 'waitP95'),
      count: `${String(queue.queued)} queued`,
      detail: `p95 wait ${minutes(queue.p95WaitSeconds)}`,
      asOf: queue.asOf,
      job: 'queue',
      help: overviewHelp.stageQueue,
    },
    {
      name: 'Agents',
      to: '/agents',
      icon: Server,
      status: agents.status,
      health: healthOf(checks, 'idleAgents'),
      count: `${String(agents.busy)} busy`,
      detail: `${String(agents.idle)} idle · ${String(agents.offline)} offline`,
      asOf: agents.asOf,
      job: 'agents',
      help: overviewHelp.stageAgents,
    },
    {
      name: 'Running',
      to: '/pipelines',
      icon: Workflow,
      status: running.status,
      health: running.status === 'ready' ? 'ok' : 'unknown',
      count: `${String(running.running)} running`,
      detail: 'pipeline runs in progress',
      asOf: running.asOf,
      job: 'builds',
      help: overviewHelp.stageRunning,
    },
    {
      name: 'Results',
      to: '/failures',
      icon: Activity,
      status: results.status,
      health: healthOf(checks, 'failedRuns'),
      count: `${String(results.succeededLastHour)} succeeded`,
      detail: `${String(results.failedLastHour)} failed in the last hour`,
      asOf: results.asOf,
      job: 'builds',
      help: overviewHelp.stageResults,
    },
  ];
}

const healthText: Record<Health, string> = { ok: 'Healthy', warning: 'Needs attention', unknown: 'Unknown' };

function HealthIcon({ health, className }: { health: Health; className?: string }) {
  if (health === 'ok') {
    return <CircleCheck aria-hidden="true" className={cn('size-4 shrink-0 text-success', className)} />;
  }
  if (health === 'warning') {
    return <TriangleAlert aria-hidden="true" className={cn('size-4 shrink-0 text-warning', className)} />;
  }
  return <CircleHelp aria-hidden="true" className={cn('size-4 shrink-0 text-muted-foreground', className)} />;
}

const unavailableText: Record<Exclude<StageStatus, 'ready'>, string> = {
  notCollected: 'Not collected yet',
  notAvailable: 'Not available for this account',
};

/** The flow Queue → Agents → Running → Results: linked stages, with dots that travel as fast as work flows. */
function Flow({ data }: { data: OverviewResponse }) {
  const [asList, setAsList] = useState(false);
  const stages = stagesOf(data);
  const warnings = useStageWarnings(data.connectionId);
  // Activity on each link: jobs waiting for an agent, agents at work, and runs finished in the last hour.
  const activity = [
    data.queue.queued,
    data.agents.busy,
    data.results.succeededLastHour + data.results.failedLastHour,
  ];
  const label = stages
    .map(
      (stage) => `${stage.name}: ${stage.status === 'ready' ? stage.count : unavailableText[stage.status]}`,
    )
    .join(', ');
  return (
    <GlassCard className="min-w-0">
      <section aria-label="Platform flow" className="flex min-w-0 flex-col gap-4 p-5">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 className="flex items-center gap-1.5 text-base font-semibold">
            Platform flow
            <HelpTip name={overviewHelp.flow.name}>{overviewHelp.flow.text}</HelpTip>
          </h2>
          <Button
            variant="outline"
            size="sm"
            onClick={() => {
              setAsList(!asList);
            }}
          >
            {asList ? 'Show as flow' : 'Show as list'}
          </Button>
        </div>
        {asList ? (
          <ul
            aria-label="Platform flow stages"
            className="flex flex-col divide-y divide-glass-border text-sm"
          >
            {stages.map((stage) => (
              <li key={stage.name} className="flex flex-wrap items-center gap-x-3 gap-y-1 py-2">
                <HealthIcon health={stage.status === 'ready' ? stage.health : 'unknown'} />
                <span className="flex items-center gap-1 font-medium">
                  {stage.name}
                  <HelpTip name={stage.help.name}>{stage.help.text}</HelpTip>
                </span>
                <span>
                  {stage.status === 'ready'
                    ? `${stage.count} · ${stage.detail}`
                    : unavailableText[stage.status]}
                </span>
                <StageFreshness asOf={stage.asOf} warning={warnings(stage.job)} />
              </li>
            ))}
          </ul>
        ) : (
          <div
            role="group"
            aria-label={`Platform flow. ${label}.`}
            className="flex min-w-0 flex-col items-stretch gap-2 md:flex-row md:items-center"
          >
            {stages.map((stage, index) => (
              <div
                key={stage.name}
                className="flex min-w-0 flex-1 flex-col items-stretch gap-2 md:flex-row md:items-center"
              >
                {index > 0 ? <Connector dots={dotsFor(activity[index - 1] ?? 0)} /> : null}
                <StageCard stage={stage} warning={warnings(stage.job)} />
              </div>
            ))}
          </div>
        )}
      </section>
    </GlassCard>
  );
}

/**
 * The collector warning for each stage's job, for the chosen connection (F-034): failing before late, none while
 * the collector status is loading or unavailable.
 */
function useStageWarnings(connectionId: string): (job: string) => FreshnessWarning | null {
  const status = useCollectorStatus(true);
  const jobs = status.isSuccess ? status.data.filter((row) => row.profileId === connectionId) : [];
  return (job) => worstWarning(jobs.filter((row) => row.job === job).map((row) => row.state));
}

/** A stage's "updated 12 s ago", ticking, with its collector warning; "no data yet" before the first collection. */
function StageFreshness({ asOf, warning }: { asOf: string | null; warning: FreshnessWarning | null }) {
  return asOf === null ? (
    <span className="text-xs text-muted-foreground">no data yet</span>
  ) : (
    <UpdatedAgo asOf={asOf} warning={warning} />
  );
}

function StageCard({ stage, warning }: { stage: StageView; warning: FreshnessWarning | null }) {
  const ready = stage.status === 'ready';
  const health = ready ? stage.health : 'unknown';
  const Icon = stage.icon;
  return (
    // The tip sits beside the link, never inside it: a button inside a link is invalid and confuses assistive tech.
    <div className="relative flex min-w-0 flex-1">
      <Link
        to={stage.to}
        className={cn(
          'flex min-w-0 flex-1 flex-col gap-1 rounded-lg border px-4 py-3 pr-14 transition-colors hover:bg-glass',
          health === 'ok' && 'border-success/60',
          health === 'warning' && 'border-warning/70',
          health === 'unknown' && 'border-glass-border',
        )}
      >
        <span className="flex items-center justify-between gap-2 text-sm font-medium">
          <span className="flex items-center gap-2">
            <Icon aria-hidden="true" className="size-4 text-muted-foreground" />
            {stage.name}
          </span>
          <HealthIcon health={health} />
        </span>
        <span className="text-xl font-semibold tabular-nums">{ready ? stage.count : '–'}</span>
        <span className="text-xs text-muted-foreground">
          {stage.status === 'ready' ? stage.detail : unavailableText[stage.status]}
        </span>
        <span className="text-xs text-muted-foreground">{healthText[health]}</span>
        <StageFreshness asOf={stage.asOf} warning={warning} />
      </Link>
      <HelpTip name={stage.help.name} className="absolute top-3 right-3">
        {stage.help.text}
      </HelpTip>
    </div>
  );
}

/** A link between two stages, with up to four dots moving along it (none under reduced motion). */
function Connector({ dots }: { dots: number }) {
  return (
    <svg
      aria-hidden="true"
      viewBox="0 0 72 16"
      width="72"
      height="16"
      className="mx-auto shrink-0 rotate-90 md:mx-0 md:rotate-0"
      data-dots={dots}
    >
      <line x1="4" y1="8" x2="68" y2="8" className="stroke-glass-border" strokeWidth="2" />
      <path d="M62 3 L68 8 L62 13" className="fill-none stroke-glass-border" strokeWidth="2" />
      {Array.from({ length: dots }, (_, index) => (
        <circle
          key={index}
          cx="6"
          cy="8"
          r="3"
          className={cn('app-flow-dot fill-accent', index > 0 && `app-flow-dot-${String(index + 1)}`)}
        />
      ))}
    </svg>
  );
}

const checkText: Record<Health, string> = { ok: '✓ ok', warning: '⚠ warning', unknown: '? unknown' };

function HealthChecklist({ checks }: { checks: OverviewCheck[] }) {
  return (
    <GlassCard className="min-w-0">
      <section aria-label="Health checks" className="flex min-w-0 flex-col gap-3 p-5">
        <h2 className="flex items-center gap-1.5 text-base font-semibold">
          Health checks
          <HelpTip name={overviewHelp.healthChecks.name}>{overviewHelp.healthChecks.text}</HelpTip>
        </h2>
        <ul className="flex flex-col gap-3">
          {checks.map((check) => (
            <li key={check.id} className="flex items-start gap-3 text-sm">
              <HealthIcon health={check.status} className="mt-0.5 size-5" />
              <span className="flex min-w-0 flex-col">
                <span className="flex items-center gap-1 font-medium">
                  {check.label}
                  <CheckHelp id={check.id} />
                </span>
                <span className="text-muted-foreground">{`${checkText[check.status]} · ${check.value}`}</span>
                {check.reason !== null ? <span className="text-xs">{check.reason}</span> : null}
              </span>
            </li>
          ))}
        </ul>
      </section>
    </GlassCard>
  );
}

function CheckHelp({ id }: { id: string }) {
  const help = overviewCheckHelp[id];
  return help === undefined ? null : <HelpTip name={help.name}>{help.text}</HelpTip>;
}

const platformText = { up: 'Up', degraded: 'Degraded', down: 'Down', unknown: 'Unknown' } as const;

function Chip({
  to,
  label,
  value,
  asOf,
  icon,
  help,
}: {
  to: string;
  label: string;
  value: string;
  asOf: string | null;
  icon: ReactNode;
  help: HelpEntry;
}) {
  return (
    // As in the flow, the tip sits beside the link, in the chip's top corner. Label, value, and time stack in one
    // column so the time never squeezes the label; chips share a row's height, and a lone last chip spans the row.
    <li className="relative sm:[&:last-child:nth-child(odd)]:col-span-2">
      <Link
        to={to}
        className="flex h-full items-start gap-3 rounded-lg border border-glass-border py-2.5 pr-9 pl-3 text-sm transition-colors hover:bg-glass"
      >
        <span className="mt-0.5 shrink-0">{icon}</span>
        <span className="flex min-w-0 flex-1 flex-col gap-0.5">
          <span className="text-muted-foreground">{label}</span>
          <span className="text-base font-semibold tabular-nums">{value}</span>
          {asOf === null ? null : (
            <span className="text-xs text-muted-foreground">{`${durationSince(asOf)} ago`}</span>
          )}
        </span>
      </Link>
      <HelpTip name={help.name} className="absolute top-2.5 right-2.5">
        {help.text}
      </HelpTip>
    </li>
  );
}

function SystemLayer({ data }: { data: OverviewResponse }) {
  const { platform, productionDeployments, changeFailureRate, openPullRequests } = data;
  const notCollected = 'Not collected yet';
  const platformIcon =
    platform.status === 'up' ? (
      <CircleCheck aria-hidden="true" className="size-5 shrink-0 text-success" />
    ) : platform.status === 'unknown' ? (
      <CircleHelp aria-hidden="true" className="size-5 shrink-0 text-muted-foreground" />
    ) : platform.status === 'down' ? (
      <CircleX aria-hidden="true" className="size-5 shrink-0 text-failure" />
    ) : (
      <TriangleAlert aria-hidden="true" className="size-5 shrink-0 text-warning" />
    );
  return (
    <GlassCard className="min-w-0">
      <section aria-label="System layer" className="flex min-w-0 flex-col gap-3 p-5">
        <h2 className="flex items-center gap-1.5 text-base font-semibold">
          System layer
          <HelpTip name={overviewHelp.systemLayer.name}>{overviewHelp.systemLayer.text}</HelpTip>
        </h2>
        <ul className="grid grid-cols-1 gap-2 sm:grid-cols-2">
          <Chip
            to="/platform"
            label="Platform"
            help={overviewHelp.platform}
            value={platform.status === 'unknown' ? notCollected : platformText[platform.status]}
            asOf={platform.asOf}
            icon={platformIcon}
          />
          <Chip
            to="/environments"
            label="Production deployments (7 days)"
            help={overviewHelp.productionDeployments}
            value={productionDeployments.value === null ? notCollected : String(productionDeployments.value)}
            asOf={productionDeployments.asOf}
            icon={<Rocket aria-hidden="true" className="size-5 shrink-0 text-muted-foreground" />}
          />
          {changeFailureRate.setUp ? (
            <Chip
              to="/trends"
              label="Change failure rate (30 days)"
              help={overviewHelp.changeFailureRate}
              value={formatRate(changeFailureRate.rate)}
              asOf={changeFailureRate.asOf}
              icon={<ShieldAlert aria-hidden="true" className="size-5 shrink-0 text-muted-foreground" />}
            />
          ) : null}
          <Chip
            to="/pull-requests"
            label="Open pull requests"
            help={overviewHelp.openPullRequests}
            value={openPullRequests.value === null ? notCollected : String(openPullRequests.value)}
            asOf={openPullRequests.asOf}
            icon={<GitPullRequest aria-hidden="true" className="size-5 shrink-0 text-muted-foreground" />}
          />
        </ul>
      </section>
    </GlassCard>
  );
}
