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
};
export const viewerUser = { name: 'victor', roles: ['Viewer'], mustChangePassword: false, canSignOut: false };
export const operatorUser = {
  name: 'olga',
  roles: ['Viewer', 'Operator'],
  mustChangePassword: false,
  canSignOut: false,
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

/** One job's collection status for the default profile; never collected unless overridden. */
export function collectorStatus(overrides: Partial<CollectorJobStatus> = {}): CollectorJobStatus {
  return {
    profileId: '11111111-1111-4111-8111-111111111111',
    profileName: 'Local mock',
    collection: 'DefaultCollection',
    job: 'agents',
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

/** A pool card's data; one online idle agent on 3.230.0 unless overridden. */
export function pool(overrides: Partial<PoolSummary> = {}): PoolSummary {
  return {
    collection: 'DefaultCollection',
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

/** One agent as of the latest snapshot; online, idle, on 3.230.0 unless overridden. */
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
    ...overrides,
  };
}

export const defaultHandlers = [
  http.get('*/api/me', () => HttpResponse.json(adminUser)),
  http.get('*/api/connections', () => HttpResponse.json([])),
  http.get('*/api/admin/connections', () => HttpResponse.json([])),
  http.post('*/api/admin/connections/:id/test', () => HttpResponse.json(testResult())),
  http.get('*/api/collector/status', () => HttpResponse.json([])),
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
