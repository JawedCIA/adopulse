import { CircleAlert, CircleCheck, CircleHelp, TriangleAlert, X } from 'lucide-react';
import { useEffect, useState } from 'react';
import { Link, useNavigate } from 'react-router';

import { applyTheme, DARK_SCHEME_QUERY, resolveTheme } from '@/app/theme';
import { durationSince } from '@/features/agents/format';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { useLiveUpdates, type LiveState } from '@/features/live/live-updates';
import { useAlerts } from '@/features/alerts/api';
import { useActiveDeployments } from '@/features/environments/api';
import { useFailedRuns } from '@/features/failures/api';
import { useAllAgents } from '@/features/ops/api';
import { useInventory, useOverview, useTimeline, type OverviewResponse } from '@/features/overview/api';
import { usePlatformHealth, type PlatformHealth } from '@/features/platform/api';
import { readThemePreference } from '@/lib/preferences';
import { cn } from '@/lib/utils';

import { useWallToday } from './api';
import { problemsOf } from './attention';
import { AttentionBanner } from './attention-banner';
import { Constellation } from './constellation';
import { DeploymentsCard } from './deployments-card';
import { useDrift } from './drift';
import { KeyFigures } from './key-figures';
import { InventoryRibbon } from './inventory-ribbon';
import { PlatformStrip } from './platform-strip';
import { ServerBand } from './server-band';
import { serverStatus } from './server-status';
import { isSignedOut, SignedOut, useRetryWhileSignedOut } from './signed-out';
import { Ticker, tickerItems } from './ticker';
import { WallFlow } from './wall-flow';
import { headline, orientationOf, wallType, type Headline } from './wall-layout';

/**
 * Wall mode (F-086): a full-screen live screen for a TV or a large monitor, with no sidebar or header. Dark unless
 * the user chose the light theme. Esc or the corner button goes back to the Overview.
 */
export function WallPage() {
  const { connections, current } = useSelectedConnection();
  const live = useLiveUpdates(current?.id);
  const overview = useOverview(current?.id);
  const timeline = useTimeline(current?.id);
  const agents = useAllAgents(current?.id);
  const platform = usePlatformHealth(current?.id, '1h');
  const inventory = useInventory(current?.id);
  const today = useWallToday(current?.id);
  const deployments = useActiveDeployments(current?.id, '');
  const failed = useFailedRuns(current?.id, recentFailures);
  const alerts = useAlerts(current?.id, 'open');
  const { width, height } = useWindowSize();
  const orientation = orientationOf(width, height);
  const drift = useDrift();
  const signedOut = isSignedOut([
    connections.error,
    overview.error,
    timeline.error,
    agents.error,
    platform.error,
    inventory.error,
    today.error,
  ]);
  useRetryWhileSignedOut(signedOut);
  useWallTheme();
  useEscapeToLeave();
  useEffect(() => {
    document.title = 'Wall · AdoPulse';
  }, []);

  return (
    <div
      data-orientation={orientation}
      className="fixed inset-0 flex flex-col overflow-hidden bg-background p-[2vh] text-foreground"
    >
      <Link
        to="/"
        aria-label="Leave wall mode"
        className="absolute top-[1vh] right-[1vh] z-10 rounded-full p-2 text-muted-foreground opacity-40 hover:opacity-100 focus-visible:opacity-100 focus-visible:outline-2 focus-visible:outline-accent"
      >
        <X aria-hidden="true" className="size-5" />
      </Link>
      <main
        className="flex min-h-0 flex-1 flex-col gap-[1.5vh]"
        data-drift={`${String(drift.x)},${String(drift.y)}`}
        style={{ transform: `translate(${String(drift.x)}px, ${String(drift.y)}px)` }}
      >
        {body()}
      </main>
    </div>
  );

  function body() {
    if (signedOut) {
      return <SignedOut />;
    }
    if (connections.isPending || (current !== undefined && overview.isPending)) {
      return <Centered>Loading the wall…</Centered>;
    }
    if (connections.isError || overview.isError) {
      return (
        <Centered>
          <span role="alert">The wall could not load its data. It tries again by itself.</span>
        </Centered>
      );
    }
    if (current === undefined) {
      return (
        <Centered>
          <span>No Azure DevOps connection yet. An administrator adds one in Settings.</span>
        </Centered>
      );
    }
    const data = overview.data;
    if (data === undefined) {
      return <Centered>Loading the wall…</Centered>;
    }
    const problems = problemsOf(data.checks, alerts.data?.alerts ?? []);
    const affected = new Set(problems.map((problem) => problem.panel));
    const stale = data.freshness.some(
      (entry) => entry.collectorState === 'late' || entry.collectorState === 'failing',
    );
    const collected = data.freshness.some((entry) => entry.collectorState !== 'never');
    const asOf = oldest(data.freshness.map((entry) => entry.asOf));
    return (
      <>
        <WallHeader
          title={headline({ problems: problems.length, collected, platform: data.platform.status })}
          asOf={asOf}
          live={live}
          stale={stale}
        />
        <AttentionBanner problems={problems} />
        <WallServer
          platform={platform.data}
          freshness={data.freshness}
          collections={inventory.data?.collections ?? current.collections.length}
          collectionsAnswering={inventory.data?.collectionsAnswering ?? 0}
        />
        <InventoryRibbon data={inventory.data} />
        <div
          data-stale={stale ? 'true' : undefined}
          className={cn(
            'grid min-h-0 flex-1 gap-[1.5vh] transition-opacity',
            stale && 'opacity-50',
            orientation === 'landscape'
              ? 'grid-cols-[minmax(0,3fr)_minmax(0,2fr)]'
              : 'grid-rows-[minmax(0,1fr)_auto]',
          )}
        >
          <div
            data-alert={affected.has('agents') ? 'true' : undefined}
            className={cn(
              'relative min-h-0 rounded-2xl border bg-glass p-[2vh]',
              affected.has('agents') ? 'border-2 border-failure' : 'border-glass-border',
            )}
          >
            {affected.has('agents') && (
              <TriangleAlert
                aria-label="Agents need attention"
                role="img"
                className="absolute top-[1vh] right-[1vh] size-[3vh] text-failure"
              />
            )}
            <Constellation agents={agents.data?.agents ?? []} viewportHeight={height} />
          </div>
          <div className="flex min-h-0 flex-col gap-[1.5vh] overflow-hidden *:shrink-0 *:last:min-h-0 *:last:shrink">
            <PlatformStrip today={today.data} />
            <KeyFigures
              overview={data}
              points={timeline.data?.points ?? []}
              alerted={{ queue: affected.has('queue'), failures: affected.has('failures') }}
            />
            <WallFlow overview={data} />
            <DeploymentsCard
              active={deployments.data}
              productionToday={today.data?.productionDeploymentsToday}
              now={Date.now()}
            />
          </div>
        </div>
        <Ticker
          items={tickerItems(alerts.data?.alerts ?? [], failed.data?.pages[0]?.runs ?? [], Date.now())}
        />
      </>
    );
  }
}

/** The server band, ticking every second so "last heard" and the stale rule follow the clock. */
function WallServer({
  platform,
  freshness,
  collections,
  collectionsAnswering,
}: {
  platform: PlatformHealth | undefined;
  freshness: OverviewResponse['freshness'];
  collections: number;
  collectionsAnswering: number;
}) {
  const now = useNow();
  const status = serverStatus({
    platform:
      platform === undefined
        ? undefined
        : {
            status: platform.status,
            reasons: platform.reasons,
            lastContact: platform.lastContact,
            p95Ms: platform.overall.p95Ms,
          },
    collections,
    collectionsAnswering,
    freshness,
    now,
  });
  return (
    <ServerBand
      status={status}
      platform={platform}
      collections={collections}
      collectionsAnswering={collectionsAnswering}
    />
  );
}

const recentFailures = { window: '24h', project: '', definition: '' } as const;

const headlineIcon = { ok: CircleCheck, warning: TriangleAlert, problem: CircleAlert, unknown: CircleHelp };
const headlineTone = {
  ok: 'text-success',
  warning: 'text-warning',
  problem: 'text-failure',
  unknown: 'text-muted-foreground',
};

function WallHeader({
  title,
  asOf,
  live,
  stale,
}: {
  title: Headline;
  asOf: string | null;
  live: LiveState;
  stale: boolean;
}) {
  const now = useNow();
  const Icon = headlineIcon[title.tone];
  return (
    <header className="flex flex-wrap items-center justify-between gap-[2vh] pr-[4vh]">
      <h1
        className={cn('flex items-center gap-[1.5vh] font-bold', headlineTone[title.tone])}
        style={{ fontSize: wallType.headline }}
      >
        <Icon aria-hidden="true" className="size-[1em] shrink-0" />
        {title.text}
      </h1>
      <div className="flex flex-col items-end">
        <time
          dateTime={new Date(now).toISOString()}
          className="font-bold tabular-nums leading-none"
          style={{ fontSize: wallType.clock }}
        >
          {new Date(now).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit' })}
        </time>
        {stale && asOf !== null ? (
          <p
            role="status"
            className="flex items-center gap-2 font-bold text-warning"
            style={{ fontSize: wallType.figure }}
          >
            <TriangleAlert aria-hidden="true" className="size-[1em] shrink-0" />
            {`Data is ${durationSince(asOf, now)} old`}
          </p>
        ) : (
          <p className="flex items-center gap-2 text-muted-foreground" style={{ fontSize: wallType.label }}>
            <LiveMarker live={live} />
            {asOf === null ? 'No data yet' : `Data as of ${durationSince(asOf, now)} ago`}
          </p>
        )}
      </div>
    </header>
  );
}

function LiveMarker({ live }: { live: LiveState }) {
  if (live === 'live') {
    return (
      <span className="inline-flex items-center gap-1.5 font-semibold text-success">
        <span aria-hidden="true" className="relative flex size-[1.1vh]">
          <span className="absolute inline-flex size-full rounded-full bg-success opacity-75 motion-safe:animate-ping" />
          <span className="relative inline-flex size-full rounded-full bg-success" />
        </span>
        Live
      </span>
    );
  }
  return <span className="font-semibold">{live === 'reconnecting' ? 'Reconnecting' : 'Refreshing'}</span>;
}

function Centered({ children }: { children: React.ReactNode }) {
  return (
    <div
      className="flex flex-1 items-center justify-center text-center text-muted-foreground"
      style={{ fontSize: wallType.label }}
    >
      {children}
    </div>
  );
}

function oldest(times: (string | null)[]): string | null {
  const known = times.filter((time): time is string => time !== null);
  return known.length === 0 ? null : known.reduce((a, b) => (new Date(a) < new Date(b) ? a : b));
}

function useNow(): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const timer = window.setInterval(() => {
      setNow(Date.now());
    }, 1000);
    return () => {
      window.clearInterval(timer);
    };
  }, []);
  return now;
}

function useWindowSize() {
  const [size, setSize] = useState(() => ({ width: window.innerWidth, height: window.innerHeight }));
  useEffect(() => {
    const update = () => {
      setSize({ width: window.innerWidth, height: window.innerHeight });
    };
    window.addEventListener('resize', update);
    return () => {
      window.removeEventListener('resize', update);
    };
  }, []);
  return size;
}

/** Dark unless the user chose light; the app's own theme comes back on leaving. */
function useWallTheme() {
  useEffect(() => {
    const preference = readThemePreference();
    applyTheme(preference === 'light' ? 'light' : 'dark');
    return () => {
      applyTheme(resolveTheme(readThemePreference(), window.matchMedia(DARK_SCHEME_QUERY).matches));
    };
  }, []);
}

function useEscapeToLeave() {
  const navigate = useNavigate();
  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        void navigate('/');
      }
    };
    window.addEventListener('keydown', onKey);
    return () => {
      window.removeEventListener('keydown', onKey);
    };
  }, [navigate]);
}
