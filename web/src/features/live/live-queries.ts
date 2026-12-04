import type { QueryClient, QueryKey } from '@tanstack/react-query';

import type { LiveChange } from './live-updates';

/**
 * The queries each collector job feeds (F-026), as key prefixes, so a finished run refetches only what it can have
 * changed. Every run also changes collection freshness, which the Overview's health checks and the collector
 * status show, so those two are refreshed for any job. Keys must match the ones in each feature's api.ts.
 */
const jobQueries: Record<string, (connectionId: string) => QueryKey[]> = {
  agents: (id) => [
    ['ops', 'pools', id],
    ['ops', 'all-agents', id],
    ['overview', 'timeline', id],
  ],
  queue: (id) => [
    ['ops', 'queue', id],
    ['ops', 'queue-waits', id],
    ['overview', 'timeline', id],
  ],
  builds: (id) => [
    ['ops', 'running-pipelines', id],
    ['ops', 'failed-runs', id],
    ['overview', 'timeline', id],
    ['trends', 'dora', id],
    ['trends', 'weekly', id],
  ],
  tests: (id) => [
    ['insights', 'tests', id],
    ['trends', 'weekly', id],
  ],
  pullRequests: (id) => [
    ['insights', 'pull-requests', id],
    ['trends', 'dora', id],
    ['trends', 'weekly', id],
  ],
  workItems: (id) => [['insights', 'work-items', id]],
  attachments: (id) => [['insights', 'attachments', id]],
  usage: (id) => [
    ['usage', id],
    ['usage', 'people', id],
  ],
  platform: (id) => [['platform', 'health', id]],
  environments: (id) => [['environments', id]],
  // The inventory (F-076) lives under the Overview's key, which every run refreshes already.
  inventory: (id) => [['overview', id, 'inventory']],
  activeDeployments: (id) => [['ops', 'deployments-active', id]],
  taskUsage: (id) => [
    ['ops', 'tasks', id],
    ['ops', 'task-usage', id],
  ],
};

/** The query key prefixes to refetch when a run of `job` finishes for `connectionId`. */
export function queryKeysForJob(job: string, connectionId: string): QueryKey[] {
  const forJob = jobQueries[job]?.(connectionId) ?? [];
  return [...forJob, ['overview', connectionId], ['collector', 'status']];
}

/** Marks the queries a finished run fed as stale; the ones on screen refetch at once. */
export async function invalidateForChange(client: QueryClient, change: LiveChange): Promise<void> {
  await Promise.all(
    queryKeysForJob(change.job, change.connectionId).map((queryKey) =>
      client.invalidateQueries({ queryKey }),
    ),
  );
}
