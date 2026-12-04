import { describe, expect, it } from 'vitest';

import { testQueryClient } from '@/test/render-app';

import { invalidateForChange } from './live-queries';

const id = '11111111-1111-4111-8111-111111111111';
const other = '22222222-2222-4222-8222-222222222222';

/** The query keys the pages use (from each feature's api.ts), with typical filters after the connection id. */
const pageQueries = {
  pools: ['ops', 'pools', id, 'DefaultCollection'],
  allAgents: ['ops', 'all-agents', id],
  queue: ['ops', 'queue', id],
  queueWaits: ['ops', 'queue-waits', id, '24h', 'DefaultCollection', 1],
  pipelines: ['ops', 'running-pipelines', id, null],
  failures: ['ops', 'failed-runs', id, '7d', null, null],
  overview: ['overview', id],
  timeline: ['overview', 'timeline', id],
  dora: ['trends', 'dora', id, '30d', null],
  weekly: ['trends', 'weekly', id, null],
  deploymentPipelines: ['trends', 'deployment-pipelines', id],
  tests: ['insights', 'tests', id, '7d', null, null],
  pullRequests: ['insights', 'pull-requests', id, '30d', null, null],
  workItems: ['insights', 'work-items', id, null],
  attachments: ['insights', 'attachments', id, '30d', null, false, false],
  usage: ['usage', id, '30d', null],
  usagePeople: ['usage', 'people', id, '30d', null],
  platform: ['platform', 'health', id, '24h'],
  environments: ['environments', id, '30d', null, null, null, null, null],
  tiers: ['environments', 'tiers', id],
  tasks: ['ops', 'tasks', id, ''],
  taskUsage: ['ops', 'task-usage', id, '', `task:${id}`],
  activeDeployments: ['ops', 'deployments-active', id, ''],
  collector: ['collector', 'status'],
  alerts: ['alerts', id, 'open'],
  connections: ['connections'],
  otherOverview: ['overview', other],
  otherPools: ['ops', 'pools', other, 'DefaultCollection'],
} as const;

type Page = keyof typeof pageQueries;

/** Which page queries go stale when a run of `job` finishes for the connection `id`. */
async function invalidatedBy(job: string): Promise<Page[]> {
  const client = testQueryClient();
  for (const key of Object.values(pageQueries)) {
    client.setQueryData(key, { cached: true });
  }

  await invalidateForChange(client, {
    connectionId: id,
    // Agents and queue run once for the whole connection and name no collection (F-081).
    collection: job === 'agents' || job === 'queue' ? null : 'DefaultCollection',
    job,
    finishedAt: '2026-11-24T09:00:00Z',
  });

  return (Object.keys(pageQueries) as Page[]).filter(
    (page) => client.getQueryState(pageQueries[page])?.isInvalidated === true,
  );
}

describe('the queries each collector job feeds (F-026)', () => {
  it.each<[string, Page[]]>([
    ['agents', ['pools', 'allAgents', 'overview', 'timeline', 'collector']],
    ['queue', ['queue', 'queueWaits', 'overview', 'timeline', 'collector']],
    ['builds', ['pipelines', 'failures', 'overview', 'timeline', 'dora', 'weekly', 'collector']],
    ['tests', ['overview', 'weekly', 'tests', 'collector']],
    ['pullRequests', ['overview', 'dora', 'weekly', 'pullRequests', 'collector']],
    ['workItems', ['overview', 'workItems', 'collector']],
    ['attachments', ['overview', 'attachments', 'collector']],
    ['usage', ['overview', 'usage', 'usagePeople', 'collector']],
    ['platform', ['overview', 'platform', 'collector']],
    ['environments', ['overview', 'environments', 'collector']],
    ['taskUsage', ['overview', 'tasks', 'taskUsage', 'collector']],
    ['activeDeployments', ['overview', 'activeDeployments', 'collector']],
  ])('a finished %s run refetches only what it feeds', async (job, expected) => {
    const invalidated = await invalidatedBy(job);

    expect([...invalidated].sort()).toEqual([...expected].sort());
  });

  it('an unknown job refetches only the overview and collector status', async () => {
    expect(await invalidatedBy('somethingNew')).toEqual(['overview', 'collector']);
  });

  it('never touches another connection, alerts, settings, or tiers', async () => {
    const all = await Promise.all(
      [
        'agents',
        'queue',
        'builds',
        'tests',
        'pullRequests',
        'workItems',
        'attachments',
        'usage',
        'platform',
        'environments',
        'taskUsage',
        'activeDeployments',
      ].map(invalidatedBy),
    );

    const touched = new Set(all.flat());
    for (const untouched of [
      'otherOverview',
      'otherPools',
      'alerts',
      'connections',
      'tiers',
      'deploymentPipelines',
    ] as const) {
      expect(touched.has(untouched)).toBe(false);
    }
  });
});
