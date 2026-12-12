import { CircleAlert, CircleCheck, CircleHelp, Pause, Play, TriangleAlert, X } from 'lucide-react';
import { type CSSProperties, useEffect, useLayoutEffect, useRef, useState, type ReactNode } from 'react';
import { Link, useLocation, useNavigate } from 'react-router';

import { applyTheme, DARK_SCHEME_QUERY, resolveTheme } from '@/app/theme';
import { durationSince } from '@/features/agents/format';
import { useCurrentUser } from '@/features/auth/current-user';
import { useCollectorStatus } from '@/features/collector/api';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { useLiveUpdates, type LiveState } from '@/features/live/live-updates';
import { useAlerts } from '@/features/alerts/api';
import { useActiveDeployments, useEnvironments } from '@/features/environments/api';
import { useFailedRuns } from '@/features/failures/api';
import { useAllAgents } from '@/features/ops/api';
import { useInventory, useOverview, useTimeline, type OverviewResponse } from '@/features/overview/api';
import { useRunningPipelines } from '@/features/pipelines/api';
import { usePlatformHealth, type PlatformHealth } from '@/features/platform/api';
import { readThemePreference } from '@/lib/preferences';
import { cn } from '@/lib/utils';

import { AgentPools } from './agent-pools';
import { useWallToday } from './api';
import { figureAlerts, problemsOf } from './attention';
import { AttentionBanner } from './attention-banner';
import { DeploymentsCard } from './deployments-card';
import { useDrift } from './drift';
import { KeyFigures } from './key-figures';
import { InventoryRibbon } from './inventory-ribbon';
import { PlatformStrip } from './platform-strip';
import { playlist, rotationOf, sceneNames, useRotation, type SceneId } from './rotation';
import { DeploymentsScene, lastDeployments, PipelinesScene, PlatformScene } from './scenes';
import { ServerBand } from './server-band';
import { serverStatus, staleJobs } from './server-status';
import { isSignedOut, SignedOut, useRetryWhileSignedOut } from './signed-out';
import { Ticker, tickerItems } from './ticker';
import { WallFlow } from './wall-flow';
import { headline, orientationOf, sizingHeight, wallType, type Headline } from './wall-layout';
import { hasResponseData } from './wall-response';
import { WallResponseChart } from './wall-response-chart';

/**
 * Wall mode (F-086): a full-screen live screen for a TV or a large monitor, with no sidebar or header. Dark unless
 * the user chose the light theme. Esc or the corner button goes back to the Overview.
 */
export function WallPage() {
  const { connections, current } = useSelectedConnection();
  // Which job makes the data stale, for the server band (F-096); without it the band still says the data is stale.
  const collector = useCollectorStatus(current !== undefined);
  const live = useLiveUpdates(current?.id);
  const overview = useOverview(current?.id);
  const timeline = useTimeline(current?.id);
  const agents = useAllAgents(current?.id);
  const platform = usePlatformHealth(current?.id, '1h');
  // The last 24 hours, for the response-time chart and the Platform scene (F-097): one query for both.
  const response = usePlatformHealth(current?.id, '24h');
  const inventory = useInventory(current?.id);
  const today = useWallToday(current?.id);
  const deployments = useActiveDeployments(current?.id, '');
  const failed = useFailedRuns(current?.id, recentFailures);
  const alerts = useAlerts(current?.id, 'open');
  // Read through the location, not useSearchParams: that hook's bundle carries an external address the air-gapped
  // build check refuses (see lib/use-search-value.ts).
  const rotation = rotationOf(new URLSearchParams(useLocation().search));
  const rotating = rotation.seconds !== null;
  // The focus scenes' own data is read only when the address asks for them.
  const running = useRunningPipelines(
    rotating && rotation.scenes.includes('pipelines') ? current?.id : undefined,
    '',
  );
  const environments = useEnvironments(
    rotating && rotation.scenes.includes('deployments') ? current?.id : undefined,
    '30d',
    allEnvironments,
  );
  const failedRuns = failed.data?.pages[0]?.runs ?? [];
  const runningRuns = running.data?.runs ?? [];
  const activeDeployments = deployments.data?.deployments ?? [];
  const environmentList = environments.data?.environments ?? [];
  const rotationState = useRotation(
    rotation.seconds,
    playlist(rotation.scenes, {
      agents: (agents.data?.agents.length ?? 0) > 0,
      pipelines: runningRuns.length > 0 || failedRuns.length > 0,
      deployments: activeDeployments.length > 0 || lastDeployments(environmentList).length > 0,
      platform: hasResponseData(response.data?.timeline ?? []),
    }),
  );
  const scene = rotationState.scene;
  const { width, height } = useWindowSize();
  const orientation = orientationOf(width, height);
  // Every size on the wall follows this height (`--wu` is one hundredth of it), never the bare screen height.
  const unit = sizingHeight(width, height);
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
  useSpaceToPause(rotating, rotationState.toggle);
  useEffect(() => {
    document.title = 'Wall · AdoPulse';
  }, []);
  const demo = useCurrentUser().data?.demo === true;

  return (
    <div
      data-orientation={orientation}
      style={{ '--wu': `${String(unit / 100)}px` } as CSSProperties}
      className="fixed inset-0 flex flex-col overflow-hidden bg-background p-[calc(2*var(--wu))] text-foreground"
    >
      <Link
        to="/"
        aria-label="Leave wall mode"
        className="absolute top-[calc(1*var(--wu))] right-[calc(1*var(--wu))] z-10 rounded-full p-2 text-muted-foreground opacity-40 hover:opacity-100 focus-visible:opacity-100 focus-visible:outline-2 focus-visible:outline-accent"
      >
        <X aria-hidden="true" className="size-5" />
      </Link>
      {demo && (
        // F-075: the demo's data is simulated; a corner tag says so without moving the wall's layout.
        <aside
          aria-label="Demo notice"
          className="absolute bottom-[calc(0.6*var(--wu))] left-[calc(1*var(--wu))] z-10 rounded-full border border-warning/60 bg-warning/10 px-[calc(1*var(--wu))] text-[calc(1.6*var(--wu))] text-warning"
        >
          Demo data
        </aside>
      )}
      {rotation.seconds !== null && (
        <RotationControls
          seconds={rotation.seconds}
          scene={scene}
          paused={rotationState.paused}
          endsAt={rotationState.endsAt}
          left={rotationState.left}
          onToggle={rotationState.toggle}
        />
      )}
      <main
        className="flex min-h-0 flex-1 flex-col gap-[calc(1.5*var(--wu))]"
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
          controls={rotating}
        />
        <AttentionBanner problems={problems} />
        <div
          key={scene}
          data-scene={scene}
          className={cn('flex min-h-0 flex-1 flex-col gap-[calc(1.5*var(--wu))]', rotating && 'app-scene-in')}
        >
          {scene === 'main' ? mainScreen(data, current.collections.length) : focusScene(scene, stale)}
        </div>
      </>
    );

    function mainScreen(shown: OverviewResponse, configured: number) {
      return (
        <>
          <WallServer
            platform={platform.data}
            freshness={shown.freshness}
            behind={staleJobs(collector.data ?? [], shown.connectionId)}
            collections={inventory.data?.collections ?? configured}
            collectionsAnswering={inventory.data?.collectionsAnswering ?? 0}
          />
          <InventoryRibbon data={inventory.data} />
          <div
            data-stale={stale ? 'true' : undefined}
            className={cn(
              'grid min-h-0 flex-1 gap-[calc(1.5*var(--wu))] transition-opacity',
              stale && 'opacity-50',
              orientation === 'landscape'
                ? // One row held to the screen, so a column that holds too much knows it (F-097).
                  'grid-cols-[minmax(0,3fr)_minmax(0,2fr)] grid-rows-[minmax(0,1fr)]'
                : 'grid-rows-[minmax(0,1fr)_auto]',
            )}
          >
            <div
              data-alert={affected.has('agents') ? 'true' : undefined}
              className={cn(
                'relative min-h-0 rounded-2xl border bg-glass p-[calc(2*var(--wu))]',
                affected.has('agents') ? 'border-2 border-failure' : 'border-glass-border',
              )}
            >
              {affected.has('agents') && (
                <TriangleAlert
                  aria-label="Agents need attention"
                  role="img"
                  className="absolute top-[calc(1*var(--wu))] right-[calc(1*var(--wu))] size-[calc(3*var(--wu))] text-failure"
                />
              )}
              {/* The pool rows take the top two thirds (and grow only there); the chart the rest (F-097). */}
              <div className="grid h-full min-h-0 grid-rows-[minmax(0,2fr)_minmax(0,1fr)] gap-[calc(1.5*var(--wu))]">
                <AgentPools agents={agents.data?.agents ?? []} viewportHeight={unit} />
                <div className="min-h-0 border-t border-glass-border pt-[calc(1*var(--wu))]">
                  <WallResponseChart response={response} viewportHeight={unit} />
                </div>
              </div>
            </div>
            <FiguresColumn size={`${String(width)}x${String(height)}:${String(activeDeployments.length)}`}>
              {(roomForNames) => (
                <>
                  <PlatformStrip today={today.data} />
                  <KeyFigures
                    overview={shown}
                    points={timeline.data?.points ?? []}
                    alerted={figureAlerts(problems, shown.queue.queued)}
                  />
                  <WallFlow overview={shown} />
                  <DeploymentsCard
                    active={deployments.data}
                    productionToday={today.data?.productionDeploymentsToday}
                    now={Date.now()}
                    names={roomForNames}
                  />
                </>
              )}
            </FiguresColumn>
          </div>
          <Ticker items={tickerItems(alerts.data?.alerts ?? [], failedRuns, Date.now())} />
        </>
      );
    }
  }

  function focusScene(id: Exclude<SceneId, 'main'>, stale: boolean) {
    const now = Date.now();
    return (
      <div
        data-stale={stale ? 'true' : undefined}
        className={cn('min-h-0 flex-1 transition-opacity', stale && 'opacity-50')}
      >
        {id === 'agents' && (
          <div className="h-full rounded-2xl border border-glass-border bg-glass p-[calc(2*var(--wu))]">
            <AgentPools agents={agents.data?.agents ?? []} viewportHeight={unit} scale={sceneScale} />
          </div>
        )}
        {id === 'platform' && (
          <PlatformScene response={response} orientation={orientation} viewportHeight={unit} />
        )}
        {id === 'pipelines' && (
          <PipelinesScene running={runningRuns} failed={failedRuns} orientation={orientation} now={now} />
        )}
        {id === 'deployments' && (
          <DeploymentsScene
            active={activeDeployments}
            environments={environmentList}
            orientation={orientation}
            now={now}
          />
        )}
      </div>
    );
  }
}

/** The agent fleet scene tries bigger chips first, and smaller ones before it gives up names for tiles. */
/** The agents scene has the whole screen, so its rows are larger than the main screen's. */
const sceneScale = 1.5;

const allEnvironments = { collection: '', project: '', environment: '', kind: 'all', tier: '' } as const;

/**
 * The rotation's corner controls (F-087): the scene's name, pause and resume, and a thin line along the bottom
 * showing the time to the next scene. The paused state is announced.
 */
function RotationControls({
  seconds,
  scene,
  paused,
  endsAt,
  left,
  onToggle,
}: {
  seconds: number;
  scene: SceneId;
  paused: boolean;
  endsAt: number;
  left: number | null;
  onToggle: () => void;
}) {
  const now = useNow();
  const remaining = Math.max(0, Math.min(seconds * 1000, left ?? endsAt - now));
  const Icon = paused ? Play : Pause;
  return (
    <>
      <div className="absolute top-[calc(1*var(--wu))] right-[calc(6*var(--wu))] z-10 flex items-center gap-2 text-muted-foreground">
        <p role="status" className="text-sm">
          {paused ? (
            `Paused on ${sceneNames[scene]}`
          ) : (
            <span className="sr-only">{`Showing ${sceneNames[scene]}`}</span>
          )}
        </p>
        <button
          type="button"
          onClick={onToggle}
          aria-label={paused ? 'Resume rotation' : 'Pause rotation'}
          className={cn(
            'rounded-full p-2 hover:opacity-100 focus-visible:opacity-100 focus-visible:outline-2 focus-visible:outline-accent',
            paused ? 'opacity-100' : 'opacity-40',
          )}
        >
          <Icon aria-hidden="true" className="size-5" />
        </button>
      </div>
      <div
        role="progressbar"
        aria-label="Time to the next scene"
        aria-valuemin={0}
        aria-valuemax={seconds}
        aria-valuenow={Math.round(remaining / 1000)}
        aria-valuetext={`${String(Math.ceil(remaining / 1000))} seconds to the next scene`}
        className="absolute inset-x-0 bottom-0 h-[calc(0.4*var(--wu))] bg-glass-border"
      >
        <div
          className={cn('h-full', paused ? 'bg-muted-foreground' : 'bg-accent')}
          style={{ width: `${String(100 - (remaining / (seconds * 1000)) * 100)}%` }}
        />
      </div>
    </>
  );
}

/**
 * The main screen's right column (F-097). It never cuts a card off: when its cards overflow once drawn, the
 * Deployments card leaves out its line of names and keeps its counts. `size` is the screen size and what is shown;
 * when it changes, the names get another chance.
 */
function FiguresColumn({ size, children }: { size: string; children: (roomForNames: boolean) => ReactNode }) {
  const column = useRef<HTMLDivElement>(null);
  const [crowdedAt, setCrowdedAt] = useState<string | null>(null);
  const roomForNames = crowdedAt !== size;
  useLayoutEffect(() => {
    const element = column.current;
    if (!roomForNames || element === null) {
      return;
    }
    // Measured after drawing, and again whenever a card changes height (data or the web font arriving later):
    // only the drawn column says whether the names fit.
    const check = () => {
      if (element.scrollHeight > element.clientHeight + 1) {
        setCrowdedAt(size);
      }
    };
    check();
    if (typeof ResizeObserver === 'undefined') {
      return;
    }
    const observer = new ResizeObserver(check);
    observer.observe(element);
    for (const card of element.children) {
      observer.observe(card);
    }
    return () => {
      observer.disconnect();
    };
  });
  return (
    <div
      ref={column}
      data-names={roomForNames ? 'shown' : 'left-out'}
      className="flex min-h-0 flex-col gap-[calc(1.5*var(--wu))] overflow-hidden *:shrink-0"
    >
      {children(roomForNames)}
    </div>
  );
}

/** The server band, ticking every second so "last heard" and the stale rule follow the clock. */
function WallServer({
  platform,
  freshness,
  behind,
  collections,
  collectionsAnswering,
}: {
  platform: PlatformHealth | undefined;
  freshness: OverviewResponse['freshness'];
  behind: string[];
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
    behind,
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
  controls,
}: {
  title: Headline;
  asOf: string | null;
  live: LiveState;
  stale: boolean;
  /** The rotation's pause button sits in the corner too, so the clock moves further in. */
  controls: boolean;
}) {
  const now = useNow();
  const Icon = headlineIcon[title.tone];
  return (
    <header
      className={cn(
        'flex flex-wrap items-center justify-between gap-[calc(2*var(--wu))]',
        controls ? 'pr-[calc(11*var(--wu))]' : 'pr-[calc(4*var(--wu))]',
      )}
    >
      <h1
        className={cn('flex items-center gap-[calc(1.5*var(--wu))] font-bold', headlineTone[title.tone])}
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
        <span aria-hidden="true" className="relative flex size-[calc(1.1*var(--wu))]">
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

/** The space bar pauses and resumes the rotation, unless a button or field has the focus (it has its own). */
function useSpaceToPause(enabled: boolean, toggle: () => void) {
  useEffect(() => {
    if (!enabled) {
      return;
    }
    const onKey = (event: KeyboardEvent) => {
      const target = event.target;
      if (
        event.key !== ' ' ||
        (target instanceof HTMLElement && target.closest('button, a, input, select, textarea'))
      ) {
        return;
      }
      event.preventDefault();
      toggle();
    };
    window.addEventListener('keydown', onKey);
    return () => {
      window.removeEventListener('keydown', onKey);
    };
  }, [enabled, toggle]);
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
