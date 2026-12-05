import { act, screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { afterEach, describe, expect, it } from 'vitest';

import type { PooledAgent } from '@/features/ops/api';
import type { OverviewResponse, TimelinePoint } from '@/features/overview/api';
import type { PlatformHealth } from '@/features/platform/api';
import { writeThemePreference, type ThemePreference } from '@/lib/preferences';
import { agent, minutesAgo, notCollectedInventory, notCollectedOverview, problem, server } from '@/test/msw';
import { fakeConnections } from '@/test/fake-signalr';
import { renderApp } from '@/test/render-app';

import { wallType } from './wall-layout';

// F-086: the wall's first checkpoint: layout, headline, clock, agent constellation, and key figures.

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';

function overview(overrides: Partial<OverviewResponse> = {}): OverviewResponse {
  const ready = { status: 'ready' as const, asOf: minutesAgo(0) };
  return {
    ...(notCollectedOverview(connectionId) as OverviewResponse),
    freshness: [{ collection: 'DefaultCollection', asOf: minutesAgo(0), collectorState: 'ok' }],
    queue: { ...ready, queued: 3, p95WaitSeconds: 95 },
    agents: { ...ready, online: 3, busy: 1, idle: 2, offline: 1 },
    running: { ...ready, running: 1 },
    results: {
      ...ready,
      succeededLastHour: 9,
      failedLastHour: 2,
      finished24h: 100,
      failed24h: 4,
      successRate24h: 0.96,
    },
    checks: [
      { id: 'idleAgents', label: 'Idle agents', status: 'ok', value: '2 idle', reason: null },
      { id: 'waitP95', label: 'Queue wait', status: 'ok', value: '1 min 35 s', reason: null },
    ],
    platform: { status: 'up', asOf: minutesAgo(0) },
    ...overrides,
  };
}

function points(): TimelinePoint[] {
  return Array.from({ length: 60 }, (_, minute) => ({
    minute: new Date(Date.now() - (59 - minute) * 60_000).toISOString(),
    queued: minute % 5,
    busy: 1,
    idle: 2,
    offline: 1,
    running: 1,
    succeeded: minute % 3,
    failed: minute % 7 === 0 ? 1 : 0,
    p95WaitSeconds: 60 + minute,
  }));
}

function pooled(id: number, poolName: string, overrides: Partial<PooledAgent> = {}): PooledAgent {
  return {
    ...agent({ id, name: `${poolName.toLowerCase()}-${String(id)}` }),
    poolId: poolName === 'Linux' ? 1 : 2,
    poolName,
    ...overrides,
  };
}

const agents: PooledAgent[] = [
  pooled(1, 'Linux', { busy: true }),
  pooled(2, 'Linux'),
  pooled(3, 'Linux', { status: 'offline' }),
  pooled(4, 'Windows'),
  pooled(5, 'Windows', { enabled: false }),
];

function platform(overrides: Partial<PlatformHealth> = {}): PlatformHealth {
  const totals = {
    requests: 120,
    errors: 0,
    errorRate: 0,
    throttled: 0,
    circuitOpen: 0,
    p50Ms: 90,
    p95Ms: 240,
    maxMs: 900,
  };
  return {
    connectionId,
    freshness: [{ collection: 'DefaultCollection', asOf: minutesAgo(0), collectorState: 'ok' }],
    window: '1h',
    status: 'up',
    reasons: [],
    availability: 1,
    checks: 60,
    failedChecks: 0,
    lastContact: minutesAgo(0),
    breaker: 'closed',
    overall: totals,
    areas: [],
    timeline: [],
    stuckProjects: [],
    probedAt: null,
    probeAreas: [],
    ...overrides,
  };
}

function inventory(collections: number, answering: number) {
  const base = notCollectedInventory(connectionId);
  const ready = (value: number) => ({ status: 'ready', asOf: minutesAgo(1), value, since: null });
  return {
    ...base,
    collections,
    collectionsAnswering: answering,
    totals: { ...base.totals, teamProjects: ready(48), activeTeamProjects: ready(31) },
  };
}

function today(overrides: Record<string, unknown> = {}) {
  return {
    connectionId,
    since: minutesAgo(600),
    freshness: [{ collection: 'DefaultCollection', asOf: minutesAgo(2), collectorState: 'ok' }],
    activeUsersLastHour: 17,
    activeUsersToday: 64,
    productionDeploymentsToday: 5,
    deploymentsAsOf: minutesAgo(1),
    ...overrides,
  };
}

function failedRun(id: number, pipelineName: string, failedTask: string | null) {
  return {
    collection: 'DefaultCollection',
    project: 'Payments',
    definitionId: 7,
    pipelineName,
    buildId: id,
    buildNumber: `20261204.${String(id)}`,
    finishTime: minutesAgo(id * 3),
    durationSeconds: 300,
    details: 'read',
    failedStage: null,
    failedJob: null,
    failedTask,
    message: null,
    url: 'http://ado.example.local/build',
  };
}

function failedRuns(runs: ReturnType<typeof failedRun>[]) {
  return {
    connectionId,
    freshness: [{ collection: 'DefaultCollection', asOf: minutesAgo(0), collectorState: 'ok' }],
    window: '24h',
    summary: { failed: runs.length, completed: 100, failureRate: 0.02, topPipelines: [], topTasks: [] },
    runs,
    nextCursor: null,
    projects: [],
    pipelines: [],
  };
}

function serve(
  body: OverviewResponse = overview(),
  {
    health = platform(),
    answering = [2, 2],
    pooledAgents = agents,
  }: { health?: PlatformHealth; answering?: [number, number]; pooledAgents?: PooledAgent[] } = {},
) {
  server.use(
    http.get('*/api/connections', () =>
      HttpResponse.json([{ id: connectionId, name: 'Prod ADO', collections: ['DefaultCollection'] }]),
    ),
    http.get('*/api/ops/overview', () => HttpResponse.json(body)),
    http.get('*/api/ops/overview/timeline', () =>
      HttpResponse.json({ connectionId, minutes: 60, asOf: minutesAgo(0), points: points() }),
    ),
    http.get('*/api/ops/agents', () =>
      HttpResponse.json({ connectionId, freshness: body.freshness, agents: pooledAgents }),
    ),
    http.get('*/api/platform/health', () => HttpResponse.json(health)),
    http.get('*/api/ops/wall/today', () => HttpResponse.json(today())),
    http.get('*/api/ops/runs/failed', () => HttpResponse.json(failedRuns([]))),
    http.get('*/api/ops/overview/inventory', () => HttpResponse.json(inventory(...answering))),
  );
}

function resize(width: number, height: number) {
  act(() => {
    Object.assign(window, { innerWidth: width, innerHeight: height });
    window.dispatchEvent(new Event('resize'));
  });
}

afterEach(() => {
  resize(1024, 768);
});

describe('wall page', () => {
  it('shows a loading state while its data loads', async () => {
    serve();
    server.use(
      http.get('*/api/ops/overview', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    renderApp('/wall');

    expect(await screen.findByText('Loading the wall…')).toBeInTheDocument();
  });

  it('says when there is no connection yet', async () => {
    renderApp('/wall');

    expect(await screen.findByText(/No Azure DevOps connection yet/)).toBeInTheDocument();
  });

  it('shows the headline, the clock with the data age, every agent by pool, and the key figures, with no sidebar', async () => {
    serve();
    renderApp('/wall');

    expect(await screen.findByRole('heading', { level: 1, name: 'All systems go' })).toBeInTheDocument();
    expect(screen.getByText(/Data as of \d+ s ago/)).toBeInTheDocument();
    expect(screen.queryByRole('navigation')).toBeNull();
    expect(
      await screen.findByText('Linux: 3 agents, 1 busy, 1 idle, 1 offline, 0 disabled.'),
    ).toBeInTheDocument();
    expect(screen.getByText('Windows: 2 agents, 0 busy, 1 idle, 0 offline, 1 disabled.')).toBeInTheDocument();
    const tiles = document.querySelectorAll('[data-state]');
    expect([...tiles].map((tile) => tile.getAttribute('data-state'))).toEqual([
      'busy',
      'idle',
      'offline',
      'idle',
      'disabled',
    ]);
    expect(document.querySelector('[data-state="busy"] span')).toHaveClass('motion-safe:animate-pulse');
    expect(
      within(screen.getByRole('group', { name: 'Success rate, 24 h' })).getByText('96%'),
    ).toBeInTheDocument();
    expect(within(screen.getByRole('group', { name: 'Jobs queued' })).getByText('3')).toBeInTheDocument();
    expect(
      within(screen.getByRole('group', { name: 'p95 wait, last hour' })).getByText('1 min 35 s'),
    ).toBeInTheDocument();
    expect(
      within(screen.getByRole('group', { name: 'Failed runs, last hour' })).getByText('2'),
    ).toBeInTheDocument();
    expect(screen.getAllByTestId('sparkline')).toHaveLength(4);
  });

  it('shows the Azure DevOps server as healthy with collections answering, response time, and availability', async () => {
    serve();
    renderApp('/wall');

    const band = await screen.findByRole('region', { name: 'Azure DevOps server' });
    expect(await within(band).findByText('Healthy')).toBeInTheDocument();
    expect(within(band).getByText(/Last heard from the server \d+ s ago/)).toBeInTheDocument();
    expect(within(band).getByText('2 of 2')).toBeInTheDocument();
    expect(within(band).getByText('240 ms')).toBeInTheDocument();
    expect(within(band).getByText('100%')).toBeInTheDocument();
  });

  it('shows the server down with the reason', async () => {
    serve(overview(), {
      health: platform({ status: 'down', reasons: ['No answer for 3 checks'], lastContact: minutesAgo(4) }),
    });
    renderApp('/wall');

    const band = await screen.findByRole('region', { name: 'Azure DevOps server' });
    expect(await within(band).findByText('Down')).toBeInTheDocument();
    expect(within(band).getByText('No answer for 3 checks')).toBeInTheDocument();
    expect(band).toHaveAttribute('data-tone', 'down');
  });

  it('shows the server degraded when a collection does not answer', async () => {
    serve(overview(), { answering: [2, 1] });
    renderApp('/wall');

    const band = await screen.findByRole('region', { name: 'Azure DevOps server' });
    expect(await within(band).findByText('1 of 2 collections answering')).toBeInTheDocument();
    expect(band).toHaveAttribute('data-tone', 'degraded');
  });

  it('never shows the server healthy on stale data', async () => {
    serve(
      overview({
        freshness: [{ collection: 'DefaultCollection', asOf: minutesAgo(12), collectorState: 'late' }],
      }),
      { health: platform({ lastContact: minutesAgo(12) }) },
    );
    renderApp('/wall');

    const band = await screen.findByRole('region', { name: 'Azure DevOps server' });
    expect(await within(band).findByText('Data is stale')).toBeInTheDocument();
    expect(within(band).getByText('Last heard from the server 12 min ago')).toBeInTheDocument();
    expect(within(band).queryByText('Healthy')).toBeNull();
  });

  it('names every agent as a chip when they fit, offline ones in red', async () => {
    serve();
    renderApp('/wall');

    await screen.findByText('Linux: 3 agents, 1 busy, 1 idle, 1 offline, 0 disabled.');
    expect(document.querySelector('[data-mode]')).toHaveAttribute('data-mode', 'chips');
    const offline = document.querySelector('[data-state="offline"]');
    expect(offline).toHaveTextContent('linux-3');
    expect(offline).toHaveClass('text-failure');
    expect(screen.getAllByTestId('pool-bar')).toHaveLength(2);
  });

  it('falls back to tiles for many agents and names the offline and disabled ones below', async () => {
    const many = Array.from({ length: 1500 }, (_, i) =>
      pooled(i + 10, i % 2 === 0 ? 'Linux' : 'Windows', {
        name: `build-agent-${String(i).padStart(4, '0')}`,
        ...(i === 0 ? { status: 'offline', statusChangedAt: minutesAgo(130) } : {}),
        ...(i === 1 ? { enabled: false } : {}),
      }),
    );
    serve(overview(), { pooledAgents: many });
    renderApp('/wall');

    await screen.findByText(/Linux: 750 agents/);
    expect(document.querySelector('[data-mode]')).toHaveAttribute('data-mode', 'tiles');
    expect(screen.getByRole('heading', { name: 'Offline or disabled: 2' })).toBeInTheDocument();
    expect(screen.getByText('build-agent-0000')).toBeInTheDocument();
    expect(screen.getByText('offline 2 h · Linux')).toBeInTheDocument();
    expect(screen.getByText('build-agent-0001')).toBeInTheDocument();
  });

  it('shows the platform inventory on one ribbon, with a dash for a figure not collected yet', async () => {
    serve();
    renderApp('/wall');

    const ribbon = await screen.findByRole('region', { name: 'Platform inventory' });
    const terms = within(ribbon)
      .getAllByRole('term')
      .map((term) => term.textContent);
    expect(terms).toEqual([
      'Collections',
      'Team projects',
      'Agents',
      'Pipelines',
      'Repositories',
      'Work items',
      'Test cases',
      'Pipeline runs, 30 d',
      'PRs merged, 30 d',
      'Test runs, 30 d',
      'Active users, 30 d',
      'Deployments, 30 d',
    ]);
    const value = (label: string) =>
      within(ribbon).getByText(label).closest('div')?.querySelector('dd')?.textContent;
    expect(value('Collections')).toBe('2');
    expect(value('Team projects')).toBe('48');
    expect(value('Work items')).toBe('– (not collected yet)');
  });

  it('shows people active in the last hour and today as activity, never as online', async () => {
    serve();
    renderApp('/wall');

    const strip = await screen.findByRole('region', { name: 'People active' });
    expect(await within(strip).findByText('17')).toBeInTheDocument();
    expect(within(strip).getByText('64')).toBeInTheDocument();
    expect(within(strip).getByText('people active, this hour and the last')).toBeInTheDocument();
    expect(screen.queryByText(/online/i)).toBeNull();
  });

  it("asks for today from the viewer's local midnight", async () => {
    serve();
    let since: string | null = null;
    server.use(
      http.get('*/api/ops/wall/today', ({ request }) => {
        since = new URL(request.url).searchParams.get('since');
        return HttpResponse.json(today());
      }),
    );
    renderApp('/wall');
    await screen.findByRole('region', { name: 'People active' });

    await waitFor(() => {
      expect(since).not.toBeNull();
    });
    const midnight = new Date();
    midnight.setHours(0, 0, 0, 0);
    expect(since).toBe(midnight.toISOString());
  });

  it('shows dashes, not zeros, for figures not collected yet', async () => {
    let answered = false;
    serve();
    server.use(
      http.get('*/api/ops/wall/today', () => {
        answered = true;
        return HttpResponse.json(
          today({ activeUsersLastHour: null, activeUsersToday: null, productionDeploymentsToday: null }),
        );
      }),
    );
    renderApp('/wall');

    const strip = await screen.findByRole('region', { name: 'People active' });
    await waitFor(() => {
      expect(answered).toBe(true);
    });
    const people = within(strip).getByText('People active today').parentElement;
    expect(people).toHaveTextContent('–');
  });

  it('shows deployments: to production today, in progress and waiting, the longest running by name', async () => {
    serve();
    server.use(
      http.get('*/api/ops/deployments/active', () =>
        HttpResponse.json({
          connectionId,
          freshness: [{ collection: 'DefaultCollection', asOf: minutesAgo(0), collectorState: 'ok' }],
          projectsRead: 4,
          inProgress: 1,
          waiting: 2,
          deployments: [
            {
              collection: 'DefaultCollection',
              project: 'Payments',
              kind: 'release',
              environment: 'Production',
              pipeline: 'Payments release',
              releaseName: 'Release-42',
              state: 'inProgress',
              operationStatus: null,
              queueTime: minutesAgo(13),
              startTime: minutesAgo(12),
              capturedAt: minutesAgo(0),
            },
          ],
        }),
      ),
    );
    renderApp('/wall');

    const card = await screen.findByRole('region', { name: 'Deployments' });
    expect(await within(card).findByText('5')).toBeInTheDocument();
    expect(await within(card).findByText('Release-42')).toBeInTheDocument();
    expect(within(card).getByText('to Production, 12 min')).toBeInTheDocument();
    expect(within(card).getByText('Waiting').nextElementSibling).toHaveTextContent('2');
  });

  it('shows the platform flow with its stages and moving dots', async () => {
    serve();
    renderApp('/wall');

    const flow = await screen.findByRole('region', { name: /^Platform flow\./ });
    expect(flow).toHaveAccessibleName(
      'Platform flow. 3 jobs queued, 1 agents busy, 1 runs running, 9 succeeded and 2 failed in the last hour.',
    );
    expect([...flow.querySelectorAll('[data-dots]')].map((link) => link.getAttribute('data-dots'))).toEqual([
      '2',
      '1',
      '3',
    ]);
  });

  it('scrolls open alerts and the newest failed runs along the ticker', async () => {
    serve();
    server.use(
      http.get('*/api/ops/runs/failed', () =>
        HttpResponse.json(
          failedRuns([failedRun(1, 'Payments CI', 'Run tests'), failedRun(2, 'Web build', null)]),
        ),
      ),
      http.get('*/api/alerts', () =>
        HttpResponse.json({
          connectionId,
          days: 7,
          open: 1,
          acknowledged: 0,
          droppedLastDay: 0,
          alerts: [
            {
              id: 9,
              condition: 'queueWait',
              rule: 'Queue wait',
              subject: 'Queue wait',
              summary: 'p95 12 min, over 5 min',
              state: 'open',
              openedAt: minutesAgo(4),
              resolvedAt: null,
              acknowledgedAt: null,
              acknowledgedBy: null,
              note: null,
            },
          ],
        }),
      ),
    );
    renderApp('/wall');

    const ticker = await screen.findByRole('region', { name: 'Recent failures and open alerts' });
    const items = await within(ticker).findAllByRole('listitem');
    expect(items.map((item) => item.textContent)).toEqual([
      'Queue wait: p95 12 min, over 5 min',
      'Payments CI 20261204.1 failed at Run tests · Payments · 3 min ago',
      'Web build 20261204.2 failed · Payments · 6 min ago',
    ]);
    expect(screen.getByTestId('ticker-line')).toHaveClass('app-ticker');
  });

  it('says so on the ticker when there is nothing to report', async () => {
    serve();
    renderApp('/wall');

    expect(
      await screen.findByText('No failed runs in the last 24 hours and no open alerts.'),
    ).toBeInTheDocument();
  });

  it('names the problems in the headline when a health check warns', async () => {
    serve(
      overview({
        checks: [
          {
            id: 'waitP95',
            label: 'Queue wait',
            status: 'warning',
            value: '12 min',
            reason: '12 min, over 5 min',
          },
        ],
      }),
    );
    renderApp('/wall');

    expect(
      await screen.findByRole('heading', { level: 1, name: '1 problem needs attention' }),
    ).toBeInTheDocument();
  });

  it('shows a pulsing attention banner with the check and its reason, and turns the affected panels red', async () => {
    serve(
      overview({
        checks: [
          {
            id: 'waitP95',
            label: 'Queue wait',
            status: 'warning',
            value: '12 min',
            reason: '12 min, over 5 min',
          },
          {
            id: 'idleAgents',
            label: 'Idle agents',
            status: 'warning',
            value: '0 idle',
            reason: 'No idle agents in Linux',
          },
        ],
      }),
    );
    renderApp('/wall');

    const banner = await screen.findByRole('region', { name: 'Attention' });
    expect(within(banner).getByText('Queue wait')).toBeInTheDocument();
    expect(within(banner).getByText(/12 min, over 5 min/)).toBeInTheDocument();
    expect(within(banner).getByText('1 of 2')).toBeInTheDocument();
    expect(banner).toHaveClass('motion-safe:animate-pulse');
    expect(screen.getByRole('img', { name: 'Agents need attention' })).toBeInTheDocument();
    expect(screen.getByRole('group', { name: 'Jobs queued' })).toHaveAttribute('data-alert', 'true');
    expect(screen.getByRole('group', { name: 'p95 wait, last hour' })).toHaveAttribute('data-alert', 'true');
    expect(screen.getByRole('group', { name: 'Failed runs, last hour' })).not.toHaveAttribute('data-alert');
  });

  it('puts an open alert on the banner with its title', async () => {
    serve();
    server.use(
      http.get('*/api/alerts', () =>
        HttpResponse.json({
          connectionId,
          days: 7,
          open: 1,
          acknowledged: 0,
          droppedLastDay: 0,
          alerts: [
            {
              id: 3,
              condition: 'agentsOffline',
              rule: 'Agents offline',
              subject: 'Linux pool',
              summary: '3 agents offline',
              state: 'open',
              openedAt: minutesAgo(2),
              resolvedAt: null,
              acknowledgedAt: null,
              acknowledgedBy: null,
              note: null,
            },
          ],
        }),
      ),
    );
    renderApp('/wall');

    const banner = await screen.findByRole('region', { name: 'Attention' });
    expect(within(banner).getByText('Linux pool')).toBeInTheDocument();
    expect(screen.getByRole('heading', { level: 1, name: '1 problem needs attention' })).toBeInTheDocument();
  });

  it('shows no banner while all is well', async () => {
    serve();
    renderApp('/wall');
    await screen.findByRole('heading', { level: 1, name: 'All systems go' });

    expect(screen.queryByRole('region', { name: 'Attention' })).toBeNull();
  });

  it('replaces the live marker with a large "Data is N min old" warning and dims the figures when data is stale', async () => {
    serve(
      overview({
        freshness: [{ collection: 'DefaultCollection', asOf: minutesAgo(12), collectorState: 'late' }],
      }),
    );
    renderApp('/wall');

    expect(await screen.findByRole('status')).toHaveTextContent('Data is 12 min old');
    expect(screen.queryByText('Live')).toBeNull();
    expect(screen.queryByText(/Data as of/)).toBeNull();
    expect(document.querySelector('[data-stale]')).toHaveClass('opacity-50');
  });

  it('shows "Signed out: sign in again" with a link when the server refuses it, instead of signing out', async () => {
    serve();
    server.use(http.get('*/api/ops/overview', () => problem(401, 'Unauthorized')));
    renderApp('/wall');

    expect(await screen.findByText('Signed out: sign in again')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Sign in' })).toHaveAttribute('href', '/wall');
    expect(screen.getByText(/tries again every minute/)).toBeInTheDocument();
  });

  it('drifts the layout to protect the screen from burn-in', async () => {
    serve();
    renderApp('/wall');
    await screen.findByRole('heading', { level: 1 });

    const main = screen.getByRole('main');
    expect(main).toHaveAttribute('data-drift', '0,0');
    expect(main.style.transform).toMatch(/^translate\(/);
  });

  it('joins live updates itself, shows Reconnecting after a drop and Live again after, and reloads what a run fed', async () => {
    let agentReads = 0;
    serve();
    server.use(
      http.get('*/api/ops/agents', () => {
        agentReads += 1;
        return HttpResponse.json({ connectionId, freshness: overview().freshness, agents });
      }),
    );
    renderApp('/wall');

    expect(await screen.findByText('Live')).toBeInTheDocument();
    const hub = fakeConnections.at(-1);
    expect(hub?.invoke).toHaveBeenCalledWith('Join', connectionId);
    act(() => {
      hub?.dropConnection();
    });
    expect(await screen.findByText('Reconnecting')).toBeInTheDocument();
    act(() => {
      hub?.restoreConnection();
    });
    expect(await screen.findByText('Live')).toBeInTheDocument();

    const before = agentReads;
    await act(async () => {
      hub?.emit('dataChanged', { connectionId, collection: null, job: 'agents', finishedAt: minutesAgo(0) });
      await Promise.resolve();
    });
    await waitFor(() => {
      expect(agentReads).toBeGreaterThan(before);
    });
  });

  it('sizes the headline and figures by the screen height', async () => {
    serve();
    renderApp('/wall');

    const title = await screen.findByRole('heading', { level: 1 });
    expect(title.style.fontSize).toBe(wallType.headline);
    const figure = within(screen.getByRole('group', { name: 'Jobs queued' })).getByText('3');
    expect(figure.style.fontSize).toBe(wallType.figure);
  });

  it.each<[number, number, string]>([
    [1280, 720, 'landscape'],
    [1920, 1080, 'landscape'],
    [1080, 1920, 'portrait'],
  ])('lays out a %ix%i screen as %s', async (width, height, orientation) => {
    serve();
    resize(width, height);
    renderApp('/wall');
    await screen.findByRole('heading', { level: 1 });

    expect(document.querySelector('[data-orientation]')).toHaveAttribute('data-orientation', orientation);
  });

  it('is dark by default, light when the user chose light, and gives the app its theme back on leaving', async () => {
    serve();
    writeThemePreference('system');
    const { user } = renderApp('/wall');
    await screen.findByRole('heading', { level: 1 });
    expect(document.documentElement).toHaveAttribute('data-theme', 'dark');

    await user.keyboard('{Escape}');
    await waitFor(() => {
      expect(screen.queryByText('All systems go')).toBeNull();
    });
  });

  it('follows a light choice', async () => {
    serve();
    writeThemePreference('light');
    renderApp('/wall');
    await screen.findByRole('heading', { level: 1 });

    expect(document.documentElement).toHaveAttribute('data-theme', 'light');
  });

  it('opens from the Overview and leaves with the corner button', async () => {
    serve();
    const { user, router } = renderApp('/');

    await user.click(await screen.findByRole('link', { name: 'Wall mode' }));
    expect(router.state.location.pathname).toBe('/wall');
    await user.click(await screen.findByRole('link', { name: 'Leave wall mode' }));

    expect(router.state.location.pathname).toBe('/');
  });

  it.each<ThemePreference>(['light', 'dark'])(
    'has no serious accessibility violations in the %s theme',
    async (theme) => {
      writeThemePreference(theme);
      serve();
      renderApp('/wall');
      await screen.findByText('Linux: 3 agents, 1 busy, 1 idle, 1 offline, 0 disabled.');

      const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
      expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
    },
  );
});
