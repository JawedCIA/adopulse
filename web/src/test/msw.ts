import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';

import type { CollectorJobStatus } from '@/features/collector/api';
import type { AgentSummary, PoolSummary } from '@/features/ops/api';
import type { ConnectionProfile, ConnectionTestResult } from '@/features/connections/api';

// The dashboard API, faked for component tests. Defaults: an Admin with no connections.
// Tests replace handlers with server.use(...). Unhandled requests fail the test.

export const adminUser = {
  name: 'alice',
  roles: ['Viewer', 'Operator', 'Admin'],
  mustChangePassword: false,
  canSignOut: false,
  demo: false,
};
export const viewerUser = {
  name: 'victor',
  roles: ['Viewer'],
  mustChangePassword: false,
  canSignOut: false,
  demo: false,
};
export const operatorUser = {
  name: 'olga',
  roles: ['Viewer', 'Operator'],
  mustChangePassword: false,
  canSignOut: false,
  demo: false,
};

export function profile(overrides: Partial<ConnectionProfile> = {}): ConnectionProfile {
  return {
    id: '11111111-1111-4111-8111-111111111111',
    name: 'Local mock',
    kind: 'Server',
    baseUrl: 'http://localhost:5080',
    collections: ['DefaultCollection'],
    apiVersion: '7.0',
    authMode: 'Pat',
    hasSecret: true,
    trustedCaBundlePath: null,
    capabilities: [],
    version: '22222222-2222-4222-8222-222222222222',
    username: null,
    probedAt: null,
    probeSummary: null,
    probeAreas: [],
    ...overrides,
  };
}

/** A Test connection result; succeeds with both areas available unless overridden. */
export function testResult(overrides: Partial<ConnectionTestResult> = {}): ConnectionTestResult {
  return {
    succeeded: true,
    summary: 'Connected. 2 of 2 areas available.',
    probedAt: '2026-11-15T09:00:00Z',
    areas: [
      { area: 'core', status: 'available' },
      { area: 'distributedTask', status: 'available' },
    ],
    ...overrides,
  };
}

/** The collector jobs that run once per connection, through all its collections (F-081). */
const serverWideJobs = new Set(['agents', 'queue']);

/**
 * One job's collection status for the default profile; never collected unless overridden. A server-wide job
 * (agents, queue) has no collection, as the API sends it (F-081); any other job is DefaultCollection's.
 */
export function collectorStatus(overrides: Partial<CollectorJobStatus> = {}): CollectorJobStatus {
  const job = overrides.job ?? 'agents';
  return {
    profileId: '11111111-1111-4111-8111-111111111111',
    profileName: 'Local mock',
    collection: serverWideJobs.has(job) ? null : 'DefaultCollection',
    job,
    intervalSeconds: 30,
    lastStartedAt: null,
    lastFinishedAt: null,
    lastSuccessAt: null,
    lastOutcome: null,
    lastError: null,
    itemCount: null,
    lagSeconds: null,
    state: 'never',
    overlapSkips: 0,
    ...overrides,
  };
}

/** An ISO time the given number of minutes before now. */
export function minutesAgo(minutes: number): string {
  return new Date(Date.now() - minutes * 60_000).toISOString();
}

/** A pool card's data; one online idle agent on 3.230.0 unless overridden. Pools carry no collection (F-081). */
export function pool(overrides: Partial<PoolSummary> = {}): PoolSummary {
  return {
    poolId: 1,
    poolName: 'Linux',
    total: 1,
    online: 1,
    offline: 0,
    busy: 0,
    idle: 1,
    disabled: 0,
    baselineVersion: '3.230.0',
    driftedAgents: 0,
    ...overrides,
  };
}

/** One agent as of the latest snapshot; online, idle, Linux, on 3.230.0 unless overridden. */
export function agent(overrides: Partial<AgentSummary> = {}): AgentSummary {
  return {
    id: 1,
    name: 'agent-01',
    status: 'online',
    enabled: true,
    busy: false,
    version: '3.230.0',
    capturedAt: minutesAgo(0),
    currentJobName: null,
    currentRunName: null,
    currentJobStartedAt: null,
    lastJobResult: null,
    lastJobFinishedAt: null,
    statusChangedAt: null,
    versionDrift: null,
    os: 'linux',
    osDescription: 'Linux 6.8.0-1017-azure',
    ...overrides,
  };
}

export const defaultHandlers = [
  http.get('*/api/me', () => HttpResponse.json(adminUser)),
  http.get('*/api/connections', () => HttpResponse.json([])),
  http.get('*/api/admin/connections', () => HttpResponse.json([])),
  http.post('*/api/admin/connections/:id/test', () => HttpResponse.json(testResult())),
  http.get('*/api/collector/status', () => HttpResponse.json([])),
  // The sidebar's badges (F-035): nothing collected unless a test says otherwise.
  // Settings → Inventory (F-076): the default threshold.
  http.get('*/api/admin/inventory/settings', () =>
    HttpResponse.json({ activeCommitThreshold: 5, version: '00000000-0000-0000-0000-000000000000' }),
  ),
  // The Overview's inventory band (F-076): nothing collected unless a test says otherwise.
  http.get('*/api/ops/overview/inventory', ({ request }) =>
    HttpResponse.json(notCollectedInventory(new URL(request.url).searchParams.get('connectionId'))),
  ),
  http.get('*/api/ops/overview', ({ request }) =>
    HttpResponse.json(notCollectedOverview(new URL(request.url).searchParams.get('connectionId'))),
  ),
  // The Agents page's history (F-084): nothing collected unless a test says otherwise.
  http.get('*/api/ops/agents/timeline', ({ request }) =>
    HttpResponse.json(emptyAgentsTimeline(new URL(request.url))),
  ),
  http.get('*/api/ops/agents/load', ({ request }) =>
    HttpResponse.json(emptyAgentsLoad(new URL(request.url))),
  ),
  // The Tasks page (F-085): nothing collected unless a test says otherwise.
  http.get('*/api/ops/tasks', ({ request }) => HttpResponse.json(notCollectedTasks(new URL(request.url)))),
  http.get('*/api/ops/deployments/active', ({ request }) =>
    HttpResponse.json(notCollectedActiveDeployments(new URL(request.url))),
  ),
  // The header's alert bell (F-061): no alerts unless a test says otherwise.
  http.get('*/api/alerts', ({ request }) =>
    HttpResponse.json({
      connectionId: new URL(request.url).searchParams.get('connectionId'),
      days: 7,
      open: 0,
      acknowledged: 0,
      droppedLastDay: 0,
      alerts: [],
    }),
  ),
];

export const server = setupServer(...defaultHandlers);

export function problem(status: number, title: string, errors?: Record<string, string[]>) {
  return HttpResponse.json(
    { type: 'about:blank', title, status, ...(errors === undefined ? {} : { errors }) },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  );
}

/** An Overview with nothing collected yet: the sidebar shows no badges from it. */
export function notCollectedOverview(connectionId: string | null) {
  const empty = { status: 'notCollected', asOf: null };
  return {
    connectionId,
    freshness: [],
    queue: { ...empty, queued: 0, p95WaitSeconds: null },
    agents: { ...empty, online: 0, busy: 0, idle: 0, offline: 0 },
    running: { ...empty, running: 0 },
    results: {
      ...empty,
      succeededLastHour: 0,
      failedLastHour: 0,
      finished24h: 0,
      failed24h: 0,
      successRate24h: null,
    },
    checks: [],
    platform: { status: 'unknown', asOf: null },
    productionDeployments: { value: null, asOf: null },
    changeFailureRate: { setUp: false, rate: null, asOf: null },
    openPullRequests: { value: null, asOf: null },
  };
}

/** An inventory with nothing collected yet (F-076). */
export function notCollectedInventory(connectionId: string | null) {
  const none = { status: 'notCollected', asOf: null, value: null, since: null };
  const counts = {
    teamProjects: none,
    activeTeamProjects: none,
    buildPipelines: none,
    releasePipelines: none,
    repositories: none,
    workItems: none,
    testCases: none,
    pipelineRuns30d: none,
    pullRequestsMerged30d: none,
    testRuns30d: none,
    testPassRate30d: null,
    activeUsers30d: none,
    deployments30d: none,
  };
  return {
    connectionId,
    collections: 1,
    collectionsAnswering: 0,
    activeCommitThreshold: 5,
    totals: { ...counts, pools: none, agents: none, agentsOnline: none },
    byCollection: [],
  };
}

/** The Agents page's timeline with nothing collected (F-084): 24 hourly gaps, or as many as the range asks. */
export function emptyAgentsTimeline(url: URL) {
  const range = url.searchParams.get('range') ?? '24h';
  const [count, sliceSeconds] = range === '1h' ? [12, 300] : range === '7d' ? [28, 21_600] : [24, 3_600];
  const to = Date.parse('2026-11-17T10:00:00Z');
  const from = to - count * sliceSeconds * 1000;
  return {
    connectionId: url.searchParams.get('connectionId'),
    range,
    poolId: url.searchParams.has('poolId') ? Number(url.searchParams.get('poolId')) : null,
    sliceSeconds,
    from: new Date(from).toISOString(),
    to: new Date(to).toISOString(),
    asOf: null,
    slices: Array.from({ length: count }, (_, i) => ({
      start: new Date(from + i * sliceSeconds * 1000).toISOString(),
      busy: null,
      idle: null,
      offline: null,
      disabled: null,
    })),
  };
}

/** The Agents page's load with nothing collected (F-084). */
export function emptyAgentsLoad(url: URL) {
  const timeline = emptyAgentsTimeline(url);
  return {
    connectionId: timeline.connectionId,
    range: timeline.range,
    poolId: timeline.poolId,
    from: timeline.from,
    to: timeline.to,
    jobs: 0,
    notRecorded: 0,
    agents: [],
  };
}

/** The Tasks page with nothing collected (F-085): one freshness entry per asked collection, or DefaultCollection. */
export function notCollectedTasks(url: URL) {
  return {
    connectionId: url.searchParams.get('connectionId'),
    freshness: [
      {
        collection: url.searchParams.get('collection') ?? 'DefaultCollection',
        asOf: null,
        collectorState: 'never',
      },
    ],
    retentionDays: 90,
    pipelineCount: 0,
    tasks: [],
    pipelines: [],
  };
}

/** No active deployments read yet (F-088): the collector has not run for the connection. */
export function notCollectedActiveDeployments(url: URL) {
  return {
    connectionId: url.searchParams.get('connectionId'),
    freshness: [
      {
        collection: url.searchParams.get('collection') ?? 'DefaultCollection',
        asOf: null,
        collectorState: 'never',
      },
    ],
    projectsRead: 0,
    inProgress: 0,
    waiting: 0,
    deployments: [],
  };
}
