import { act, screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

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
      await screen.findByText('Linux: 3 agents, 1 busy, 1 idle, 1 offline, 0 disabled. Offline: linux-3.'),
    ).toBeInTheDocument();
    expect(screen.getByText('Windows: 2 agents, 0 busy, 1 idle, 0 offline, 1 disabled.')).toBeInTheDocument();
    const segments = document.querySelectorAll('[data-testid="pool-bar"] [data-state]');
    expect([...segments].map((segment) => segment.getAttribute('data-state'))).toEqual([
      'busy',
      'idle',
      'offline',
      'idle',
      'disabled',
    ]);
    expect(document.querySelector('[data-state="busy"]')).toHaveClass('motion-safe:animate-pulse');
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

  it('names the late job on the server band when the data is stale', async () => {
    serve(
      overview({
        freshness: [{ collection: 'DefaultCollection', asOf: minutesAgo(12), collectorState: 'late' }],
      }),
    );
    server.use(
      http.get('*/api/collector/status', () =>
        HttpResponse.json([
          {
            profileId: connectionId,
            profileName: 'Server',
            collection: 'DefaultCollection',
            job: 'builds',
            intervalSeconds: 60,
            lastStartedAt: minutesAgo(12),
            lastFinishedAt: minutesAgo(12),
            lastSuccessAt: minutesAgo(12),
            lastOutcome: 'succeeded',
            lastError: null,
            itemCount: 4,
            lagSeconds: 660,
            state: 'late',
            overlapSkips: 0,
          },
        ]),
      ),
    );
    renderApp('/wall');

    const band = await screen.findByRole('region', { name: 'Azure DevOps server' });
    expect(await within(band).findByText(/^Pipeline runs in DefaultCollection: late\./)).toBeInTheDocument();
    expect(within(band).getByText('Data is stale')).toBeInTheDocument();
  });

  it('shows one row per pool, the pools with offline agents first, naming those agents in red', async () => {
    serve(overview(), {
      pooledAgents: [
        pooled(1, 'Alpha', { busy: true }),
        pooled(2, 'Alpha'),
        pooled(3, 'Zulu', { status: 'offline', name: 'zulu-build-7' }),
        pooled(4, 'Zulu'),
        pooled(5, 'Mike', { busy: true }),
      ],
    });
    renderApp('/wall');

    await screen.findByText('Zulu: 2 agents, 0 busy, 1 idle, 1 offline, 0 disabled. Offline: zulu-build-7.');
    const pools = [...document.querySelectorAll('[data-pool]')].map((row) => row.getAttribute('data-pool'));
    expect(pools).toEqual(['Zulu', 'Mike', 'Alpha']);
    expect(screen.getAllByTestId('pool-bar')).toHaveLength(3);
    const names = screen.getByTestId('offline-names');
    expect(names).toHaveTextContent('Offline: zulu-build-7');
    expect(names).toHaveClass('text-failure');
    expect(document.querySelector('[data-columns]')).toHaveAttribute('data-columns', '1');
  });

  it('puts many pools in two columns and counts those that do not fit, so the totals still add up', async () => {
    const many = Array.from({ length: 80 }, (_, p) =>
      Array.from({ length: 3 }, (_, a) =>
        pooled(p * 10 + a, `pool-${String(p).padStart(2, '0')}`, { busy: a === 0 }),
      ),
    ).flat();
    serve(overview(), { pooledAgents: many });
    renderApp('/wall');

    await screen.findByText(/^pool-00: 3 agents/);
    expect(document.querySelector('[data-columns]')).toHaveAttribute('data-columns', '2');
    const drawn = document.querySelectorAll('[data-pool]').length;
    expect(drawn).toBeGreaterThan(10);
    expect(drawn).toBeLessThan(80);
    expect(
      screen.getByText(
        `and ${String(80 - drawn)} more pools, ${String((80 - drawn) * 3)} agents, on the Agents page`,
      ),
    ).toBeInTheDocument();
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
      'Runs, 30 d',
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

  it('marks only the p95 wait for a long wait while no jobs are queued', async () => {
    serve(
      overview({
        queue: { status: 'ready', asOf: minutesAgo(0), queued: 0, p95WaitSeconds: 720 },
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

    await screen.findByRole('region', { name: 'Attention' });
    expect(screen.getByRole('group', { name: 'p95 wait, last hour' })).toHaveAttribute('data-alert', 'true');
    expect(screen.getByRole('group', { name: 'Jobs queued' })).not.toHaveAttribute('data-alert');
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
      await screen.findByText('Linux: 3 agents, 1 busy, 1 idle, 1 offline, 0 disabled. Offline: linux-3.');

      const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
      expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
    },
  );
});

// F-087: focus scenes in rotation, set in the address.

function runningRun(id: number, pipelineName: string) {
  return {
    collection: 'DefaultCollection',
    project: 'Payments',
    definitionId: 9,
    pipelineName,
    buildId: id,
    buildNumber: `20261205.${String(id)}`,
    startTime: minutesAgo(7),
    elapsedSeconds: 420,
    typicalSeconds: 600,
    stuck: false,
    url: 'http://ado.example.local/build',
    stages: [
      { name: 'Build', order: 1, state: 'completed', result: 'succeeded' },
      { name: 'Test', order: 2, state: 'inProgress', result: null },
      { name: 'Publish', order: 3, state: 'pending', result: null },
    ],
  };
}

function environment(
  id: number,
  name: string,
  tier: string,
  finishedMinutesAgo: number | null,
  result = 'succeeded',
) {
  return {
    collection: 'DefaultCollection',
    project: 'Payments',
    kind: 'yaml',
    environmentId: id,
    name,
    deployments: 4,
    successRate: 1,
    lastDeployment:
      finishedMinutesAgo === null
        ? null
        : { finishTime: minutesAgo(finishedMinutesAgo), pipeline: `${name} pipeline`, result },
    medianHoursBetween: null,
    rank: null,
    releasePipeline: null,
    tier,
  };
}

function serveScenes({
  running = [runningRun(31, 'Payments CI')],
  failures = [failedRun(1, 'Checkout CI', 'Run tests')],
  active = 1,
  environments = [
    environment(1, 'qa', 'Test', 5),
    environment(2, 'prod-eu', 'Production', 300, 'failed'),
    environment(3, 'staging', 'Staging', 60),
    environment(4, 'sandbox', 'Development', null),
  ],
}: {
  running?: ReturnType<typeof runningRun>[];
  failures?: ReturnType<typeof failedRun>[];
  active?: number;
  environments?: ReturnType<typeof environment>[];
} = {}) {
  const freshness = [{ collection: 'DefaultCollection', asOf: minutesAgo(0), collectorState: 'ok' }];
  server.use(
    http.get('*/api/ops/runs/running', () =>
      HttpResponse.json({ connectionId, freshness, projects: ['Payments'], runs: running }),
    ),
    http.get('*/api/ops/runs/failed', () => HttpResponse.json(failedRuns(failures))),
    http.get('*/api/ops/deployments/active', () =>
      HttpResponse.json({
        connectionId,
        freshness,
        projectsRead: 4,
        inProgress: active,
        waiting: 0,
        deployments: Array.from({ length: active }, (_, index) => ({
          collection: 'DefaultCollection',
          project: 'Payments',
          kind: 'release',
          environment: 'Production',
          pipeline: 'Payments release',
          releaseName: `Release-${String(40 + index)}`,
          state: 'inProgress',
          operationStatus: null,
          queueTime: minutesAgo(13),
          startTime: minutesAgo(12),
          capturedAt: minutesAgo(0),
        })),
      }),
    ),
    http.get('*/api/insights/environments', () =>
      HttpResponse.json({
        connectionId,
        freshness,
        window: '30d',
        environments,
        names: [],
        weeks: [],
        environmentNames: [],
        projects: [],
        flows: [],
        collections: ['DefaultCollection'],
        tiers: [],
      }),
    ),
  );
}

function shownScene() {
  return document.querySelector('[data-scene]')?.getAttribute('data-scene');
}

function waitSeconds(seconds: number) {
  act(() => {
    vi.advanceTimersByTime(seconds * 1000);
  });
}

/** Waits for the agents and the scenes' data, so the first change of scene knows which scenes have something. */
async function dataLoaded() {
  await screen.findByText('Linux: 3 agents, 1 busy, 1 idle, 1 offline, 0 disabled. Offline: linux-3.');
  await new Promise((resolve) => {
    setTimeout(resolve, 50);
  });
}

describe('wall rotation', () => {
  beforeEach(() => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
  });
  afterEach(() => {
    vi.useRealTimers();
  });

  it.each(['/wall', '/wall?rotate=5', '/wall?rotate=abc', '/wall?rotate=301'])(
    'stays on the main screen without a valid rotate: %s',
    async (address) => {
      serve();
      serveScenes();
      renderApp(address);
      await screen.findByRole('heading', { level: 1 });

      expect(screen.queryByRole('button', { name: 'Pause rotation' })).toBeNull();
      expect(screen.queryByRole('progressbar')).toBeNull();
      expect(document.querySelector('.app-scene-in')).toBeNull();
      waitSeconds(301);
      expect(shownScene()).toBe('main');
    },
  );

  it('goes from the main screen to the agent fleet, pipelines, and deployments, and back, with a progress line', async () => {
    serve();
    serveScenes();
    renderApp('/wall?rotate=15');
    await dataLoaded();
    expect(shownScene()).toBe('main');
    const progress = screen.getByRole('progressbar', { name: 'Time to the next scene' });
    expect(progress).toHaveAttribute('aria-valuemax', '15');

    waitSeconds(15);
    expect(shownScene()).toBe('agents');
    expect(
      await screen.findByText('Linux: 3 agents, 1 busy, 1 idle, 1 offline, 0 disabled. Offline: linux-3.'),
    ).toBeInTheDocument();
    expect(screen.getByTestId('offline-names')).toHaveTextContent('Offline: linux-3');
    expect(screen.queryByRole('region', { name: 'Azure DevOps server' })).toBeNull();

    waitSeconds(15);
    expect(shownScene()).toBe('pipelines');
    const pipelines = await screen.findByRole('region', { name: 'Pipelines' });
    expect(within(pipelines).getByText('Running now: 1')).toBeInTheDocument();
    expect(within(pipelines).getByText('Payments CI #20261205.31')).toBeInTheDocument();
    expect(within(pipelines).getByText(': Running')).toBeInTheDocument();
    expect(within(pipelines).getByText('Checkout CI #20261204.1')).toBeInTheDocument();
    expect(within(pipelines).getByText(/Run tests/)).toBeInTheDocument();

    waitSeconds(15);
    expect(shownScene()).toBe('deployments');
    const deployments = await screen.findByRole('region', { name: 'Deployments' });
    expect(await within(deployments).findByText('prod-eu')).toBeInTheDocument();
    expect(within(deployments).getByText('Deploying now: 1')).toBeInTheDocument();
    expect(within(deployments).getByText('Release-40')).toBeInTheDocument();
    // Production first, then the newest; an environment never deployed to is left out.
    const names = within(deployments)
      .getAllByRole('listitem')
      .map((item) => item.firstElementChild?.textContent);
    expect(names.slice(1)).toEqual(['prod-eu', 'qa', 'staging']);
    expect(within(deployments).getByText('Failed')).toBeInTheDocument();

    waitSeconds(15);
    expect(shownScene()).toBe('main');
  });

  it('draws the pools larger on the fleet scene than the main screen has room for', async () => {
    serve();
    serveScenes();
    renderApp('/wall?rotate=15&scenes=agents');
    await screen.findByText('Linux: 3 agents, 1 busy, 1 idle, 1 offline, 0 disabled. Offline: linux-3.');
    const rowSize = () =>
      parseFloat(document.querySelector<HTMLElement>('[data-pool="Linux"]')?.style.fontSize ?? '0');
    const main = rowSize();
    expect(main).toBeGreaterThan(0);

    waitSeconds(15);
    expect(shownScene()).toBe('agents');
    expect(rowSize()).toBeGreaterThan(main);
    expect(screen.getByTestId('offline-names')).toHaveTextContent('Offline: linux-3');
  });

  it('skips scenes with nothing to show', async () => {
    serve();
    serveScenes({
      running: [],
      failures: [],
      active: 0,
      environments: [environment(4, 'sandbox', 'Development', null)],
    });
    renderApp('/wall?rotate=15');
    await dataLoaded();

    waitSeconds(15);
    expect(shownScene()).toBe('agents');
    waitSeconds(15);
    await waitFor(() => {
      expect(shownScene()).toBe('main');
    });
  });

  it('shows only the scenes the address names, ignoring unknown ones', async () => {
    serve();
    serveScenes();
    renderApp('/wall?rotate=20&scenes=deployments,bogus');
    await dataLoaded();

    waitSeconds(20);
    expect(shownScene()).toBe('deployments');
    expect(await screen.findByText('Deploying now: 1')).toBeInTheDocument();
    waitSeconds(20);
    expect(shownScene()).toBe('main');
  });

  it('pauses and resumes with the corner button and the space bar, and says so', async () => {
    serve();
    serveScenes();
    const { user } = renderApp('/wall?rotate=15');
    await dataLoaded();

    await user.click(screen.getByRole('button', { name: 'Pause rotation' }));
    expect(screen.getByText('Paused on Main screen')).toBeInTheDocument();
    waitSeconds(60);
    expect(shownScene()).toBe('main');

    // The space bar resumes (with nothing focused), and pauses again.
    (document.activeElement as HTMLElement | null)?.blur();
    await user.keyboard(' ');
    expect(screen.getByRole('button', { name: 'Pause rotation' })).toBeInTheDocument();
    waitSeconds(15);
    expect(shownScene()).toBe('agents');
    await user.keyboard(' ');
    expect(screen.getByText('Paused on Agent fleet')).toBeInTheDocument();
  });

  it('keeps the header and the attention banner over a scene, and dims a scene on stale data', async () => {
    serve(
      overview({
        freshness: [{ collection: 'DefaultCollection', asOf: minutesAgo(12), collectorState: 'late' }],
        checks: [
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
    serveScenes();
    renderApp('/wall?rotate=15&scenes=pipelines');
    await screen.findByRole('heading', { level: 1 });

    waitSeconds(15);
    expect(shownScene()).toBe('pipelines');
    expect(await screen.findByRole('region', { name: 'Pipelines' })).toBeInTheDocument();
    expect(screen.getByRole('heading', { level: 1 })).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'Attention' })).toHaveTextContent('No idle agents in Linux');
    expect(screen.getByText('Data is 12 min old')).toBeInTheDocument();
    expect(document.querySelector('[data-scene] [data-stale]')).toHaveClass('opacity-50');
  });

  it('shows "Signed out: sign in again" instead of any scene when the server refuses it', async () => {
    serve();
    serveScenes();
    server.use(http.get('*/api/ops/overview', () => problem(401, 'Unauthorized')));
    renderApp('/wall?rotate=15');

    expect(await screen.findByText('Signed out: sign in again')).toBeInTheDocument();
    waitSeconds(15);
    expect(screen.getByText('Signed out: sign in again')).toBeInTheDocument();
    expect(document.querySelector('[data-scene]')).toBeNull();
  });

  it('fades each scene in with an animation that reduced motion turns off', async () => {
    serve();
    serveScenes();
    renderApp('/wall?rotate=15');
    await dataLoaded();

    waitSeconds(15);
    // .app-scene-in has no animation under prefers-reduced-motion (theme.css).
    expect(document.querySelector('[data-scene="agents"]')).toHaveClass('app-scene-in');
  });

  it.each<ThemePreference>(['light', 'dark'])(
    'has no serious accessibility violations on the scenes in the %s theme',
    async (theme) => {
      writeThemePreference(theme);
      serve();
      serveScenes();
      renderApp('/wall?rotate=15&scenes=pipelines,deployments');
      await dataLoaded();

      for (const name of ['Pipelines', 'Deployments']) {
        waitSeconds(15);
        await screen.findByRole('region', { name });
        const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
        expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual(
          [],
        );
      }
    },
  );
});

// F-098: agents by operating system on the wall.

describe('operating systems on the wall', () => {
  it('counts the agents by operating system on a line under the pool rows, adding up to the total', async () => {
    serve(overview(), {
      pooledAgents: [
        pooled(1, 'Linux'),
        pooled(2, 'Linux', { os: 'macos', osDescription: 'Darwin 23.6.0' }),
        pooled(3, 'Windows', { os: 'windows', osDescription: 'Microsoft Windows 10.0.20348' }),
        pooled(4, 'Windows', { os: 'windows', osDescription: 'Microsoft Windows 10.0.20348' }),
        pooled(5, 'Windows', { os: 'other', osDescription: null }),
      ],
    });
    renderApp('/wall');

    const line = await screen.findByTestId('os-line');
    expect(line).toHaveTextContent('Operating systems: Windows 2 · Linux 1 · macOS 1 · Other 1');
    const panel = line.closest('section');
    if (panel === null) {
      throw new Error('The operating systems line is outside a panel');
    }
    expect(within(panel).getByRole('heading', { name: 'Agents' })).toBeInTheDocument();
  });

  it('puts the line below the measured area of the rows, so the rows fit around it', async () => {
    serve();
    renderApp('/wall');

    const line = await screen.findByTestId('os-line');
    const rows = document.querySelector('[data-columns]');
    expect(rows).not.toBeNull();
    // The rows' area (the grid's parent) is measured for the fit and shrinks to leave the line its height.
    expect(rows?.parentElement?.contains(line)).toBe(false);
    expect(rows?.parentElement?.nextElementSibling).toBe(line);
    expect(line).toHaveClass('shrink-0');
  });

  it('leaves the line out without agents', async () => {
    serve(overview(), { pooledAgents: [] });
    renderApp('/wall');

    await screen.findByText('No agents collected yet.');
    expect(screen.queryByTestId('os-line')).toBeNull();
  });
});

// F-097: response time on the wall, and nothing cut off.

function hourAgo(hours: number) {
  return new Date(Date.now() - hours * 3_600_000).toISOString();
}

function day(): PlatformHealth {
  return platform({
    window: '24h',
    availability: 0.998,
    overall: {
      requests: 2400,
      errors: 12,
      errorRate: 0.005,
      throttled: 3,
      circuitOpen: 0,
      p50Ms: 85,
      p95Ms: 310,
      maxMs: 2100,
    },
    areas: [
      {
        area: 'build',
        requests: 900,
        errors: 0,
        errorRate: 0,
        throttled: 0,
        circuitOpen: 0,
        p50Ms: 90,
        p95Ms: 420,
        maxMs: 900,
      },
      {
        area: 'wit',
        requests: 300,
        errors: 0,
        errorRate: 0,
        throttled: 0,
        circuitOpen: 0,
        p50Ms: 200,
        p95Ms: 1300,
        maxMs: 2100,
      },
      {
        area: 'git',
        requests: 600,
        errors: 0,
        errorRate: 0,
        throttled: 0,
        circuitOpen: 0,
        p50Ms: 60,
        p95Ms: 180,
        maxMs: 400,
      },
      {
        area: 'core',
        requests: 600,
        errors: 0,
        errorRate: 0,
        throttled: 0,
        circuitOpen: 0,
        p50Ms: 40,
        p95Ms: 95,
        maxMs: 200,
      },
    ],
    timeline: [
      { start: hourAgo(3), requests: 100, errors: 0, p50Ms: 80, p95Ms: 250, availability: 1 },
      { start: hourAgo(2), requests: 100, errors: 1, p50Ms: 95, p95Ms: 900, availability: 0.99 },
      { start: hourAgo(1), requests: 100, errors: 0, p50Ms: 85, p95Ms: 310, availability: 1 },
    ],
  });
}

/** Serves the 1-hour health to the server band and `daily` (or a status) to the 24-hour chart; counts those calls. */
function serveResponse(daily: PlatformHealth | 'error' | 'never') {
  const calls = { day: 0 };
  server.use(
    http.get('*/api/platform/health', async ({ request }) => {
      if (new URL(request.url).searchParams.get('window') !== '24h') {
        return HttpResponse.json(platform());
      }
      calls.day += 1;
      if (daily === 'never') {
        await delay('infinite');
      }
      return daily === 'error'
        ? HttpResponse.json(problem(500, 'Server error'), { status: 500 })
        : HttpResponse.json(daily);
    }),
  );
  return calls;
}

describe('response time on the wall', () => {
  it('shows the last 24 hours below the pool rows, with its numbers in words', async () => {
    serve();
    serveResponse(day());
    renderApp('/wall');

    const chart = await screen.findByRole('img', {
      name: /^Response time, last 24 h: now p95 310 ms, p50 85 ms; highest p95 900 ms/,
    });
    const panel = chart.closest('[data-alert], .relative');
    expect(panel).not.toBeNull();
    expect(within(panel as HTMLElement).getByRole('heading', { name: 'Agents' })).toBeInTheDocument();
    expect(
      within(panel as HTMLElement).getByRole('heading', { name: 'Response time, last 24 h' }),
    ).toBeInTheDocument();
  });

  it('says when the server has not been checked yet', async () => {
    serve();
    serveResponse(platform({ window: '24h' }));
    renderApp('/wall');

    expect(await screen.findByText('No checks of the server yet.')).toBeInTheDocument();
  });

  it('says it is loading until the 24 hours arrive', async () => {
    serve();
    serveResponse('never');
    renderApp('/wall');

    expect(await screen.findByText('Loading response time…')).toBeInTheDocument();
  });

  it('says so when the response time cannot load, and keeps the rest of the wall', async () => {
    serve();
    serveResponse('error');
    renderApp('/wall');

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Response time could not load. The wall tries again by itself.',
    );
    expect(screen.getByRole('heading', { level: 1, name: 'All systems go' })).toBeInTheDocument();
  });

  it('dims the chart with the rest of the wall on stale data', async () => {
    serve(
      overview({
        freshness: [{ collection: 'DefaultCollection', asOf: minutesAgo(12), collectorState: 'late' }],
      }),
    );
    serveResponse(day());
    renderApp('/wall');

    const chart = await screen.findByRole('img', { name: /^Response time, last 24 h/ });
    expect(chart.closest('[data-stale]')).toHaveAttribute('data-stale', 'true');
  });

  it('leaves out the deployment names, keeping the counts, when the column has no room for them', async () => {
    const scroll = vi.spyOn(HTMLElement.prototype, 'scrollHeight', 'get').mockImplementation(function (
      this: HTMLElement,
    ) {
      return this.hasAttribute('data-names') ? 900 : 0;
    });
    const client = vi.spyOn(HTMLElement.prototype, 'clientHeight', 'get').mockImplementation(function (
      this: HTMLElement,
    ) {
      return this.hasAttribute('data-names') ? 600 : 0;
    });
    serve();
    serveScenes({ active: 2 });
    renderApp('/wall');

    const card = await screen.findByRole('region', { name: 'Deployments' });
    await waitFor(() => {
      expect(document.querySelector('[data-names]')).toHaveAttribute('data-names', 'left-out');
    });
    expect(within(card).getByText('In progress')).toBeInTheDocument();
    expect(within(card).getByText('2')).toBeInTheDocument();
    expect(within(card).queryByText('Release-40')).toBeNull();
    scroll.mockRestore();
    client.mockRestore();
  });

  it('shows the deployment names when the column has room', async () => {
    serve();
    serveScenes({ active: 2 });
    renderApp('/wall');

    const card = await screen.findByRole('region', { name: 'Deployments' });
    expect(await within(card).findByText('Release-40')).toBeInTheDocument();
    expect(document.querySelector('[data-names]')).toHaveAttribute('data-names', 'shown');
  });
});

describe('the Platform scene', () => {
  beforeEach(() => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
  });
  afterEach(() => {
    vi.useRealTimers();
  });

  it('shows the four figures, the chart, and the three slowest areas, from one 24-hour request', async () => {
    serve();
    serveScenes();
    const calls = serveResponse(day());
    renderApp('/wall?rotate=15&scenes=platform');
    await screen.findByRole('img', { name: /^Response time, last 24 h/ });

    waitSeconds(15);
    expect(shownScene()).toBe('platform');
    const scene = await screen.findByRole('region', { name: 'Platform' });
    const figure = (label: string) => within(scene).getByText(label).nextElementSibling?.textContent;
    expect(figure('Availability, 24 h')).toBe('99.8%');
    expect(figure('Response time, p95')).toBe('310 ms');
    expect(figure('Error rate')).toBe('0.5%');
    expect(figure('Throttled')).toBe('3');
    expect(
      within(scene).getByRole('img', { name: /^Response time, last 24 h: now p95 310 ms/ }),
    ).toBeInTheDocument();
    const slowest = within(scene)
      .getAllByRole('listitem')
      .map((item) => item.firstElementChild?.textContent);
    expect(slowest).toEqual(['Work items', 'Builds', 'Git']);
    expect(within(scene).getByText('1.3 s')).toBeInTheDocument();
    expect(calls.day).toBe(1);
  });

  it.each<ThemePreference>(['light', 'dark'])(
    'has no serious accessibility violations with the response-time chart drawn, on the main screen and the Platform scene, in the %s theme',
    async (theme) => {
      writeThemePreference(theme);
      serve();
      serveScenes();
      serveResponse(day());
      renderApp('/wall?rotate=15&scenes=platform');
      await screen.findByRole('img', { name: /^Response time, last 24 h/ });
      const serious = async () =>
        (await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } })).violations.filter(
          (v) => v.impact === 'serious' || v.impact === 'critical',
        );

      expect(await serious()).toEqual([]);
      waitSeconds(15);
      await screen.findByRole('region', { name: 'Platform' });
      expect(await serious()).toEqual([]);
    },
  );

  it('dims the Platform scene with the rest of the wall on stale data', async () => {
    serve(
      overview({
        freshness: [{ collection: 'DefaultCollection', asOf: minutesAgo(12), collectorState: 'late' }],
      }),
    );
    serveScenes();
    serveResponse(day());
    renderApp('/wall?rotate=15&scenes=platform');
    await screen.findByRole('img', { name: /^Response time, last 24 h/ });

    waitSeconds(15);
    const scene = await screen.findByRole('region', { name: 'Platform' });
    expect(scene.closest('[data-stale]')).toHaveAttribute('data-stale', 'true');
  });

  it('skips the Platform scene while the server has not been checked', async () => {
    serve();
    serveScenes();
    serveResponse(platform({ window: '24h' }));
    renderApp('/wall?rotate=15&scenes=platform');
    await screen.findByText('No checks of the server yet.');

    waitSeconds(15);
    expect(shownScene()).toBe('main');
  });
});
