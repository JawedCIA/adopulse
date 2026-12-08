import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { humanize } from '@/features/agents/format';
import { apiRequest } from '@/lib/api-client';

/**
 * One collector job's freshness for one collection, or for all of a connection's collections (`collection: null`)
 * for a server-wide job such as agents and queue (F-081).
 */
export const collectorJobStatusSchema = z.object({
  profileId: z.uuid(),
  profileName: z.string(),
  collection: z.string().nullable(),
  job: z.string(),
  intervalSeconds: z.number(),
  lastStartedAt: z.string().nullable(),
  lastFinishedAt: z.string().nullable(),
  lastSuccessAt: z.string().nullable(),
  lastOutcome: z.string().nullable(),
  lastError: z.string().nullable(),
  itemCount: z.number().nullable(),
  lagSeconds: z.number().nullable(),
  state: z.enum(['never', 'ok', 'late', 'failing', 'skipped']),
  overlapSkips: z.number(),
});

export type CollectorJobStatus = z.infer<typeof collectorJobStatusSchema>;

/** What a status row's collection reads as: "All collections" for a server-wide job (F-081). */
export const ALL_COLLECTIONS = 'All collections';

export function collectionLabel(collection: string | null): string {
  return collection ?? ALL_COLLECTIONS;
}

/** Orders status rows by collection, a server-wide row (no collection) first. */
export function compareCollections(a: string | null, b: string | null): number {
  if (a === b) {
    return 0;
  }
  if (a === null) {
    return -1;
  }
  return b === null ? 1 : a.localeCompare(b);
}

/** Freshness of every collector job (GET /api/collector/status), refreshed every 15 seconds. */
export function useCollectorStatus(enabled: boolean) {
  return useQuery({
    queryKey: ['collector', 'status'],
    queryFn: ({ signal }) =>
      apiRequest('/api/collector/status', { schema: z.array(collectorJobStatusSchema), signal }),
    refetchInterval: 15_000,
    enabled,
  });
}

const jobNames: Record<string, string> = {
  agents: 'Agents',
  queue: 'Queue',
  builds: 'Pipeline runs',
  tests: 'Tests',
  pullRequests: 'Pull requests',
  workItems: 'Work items',
  attachments: 'Attachments',
  usage: 'Usage',
  platform: 'Platform health',
  environments: 'Environments',
  inventory: 'Inventory',
  taskUsage: 'Task usage',
  activeDeployments: 'Deployments in progress',
};

/** A collector job's name as people read it: "Pipeline runs" for builds, "Agents" for agents. */
export function jobName(job: string): string {
  return jobNames[job] ?? humanize(job);
}
