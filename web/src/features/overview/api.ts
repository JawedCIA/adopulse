import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { collectionFreshnessSchema } from '@/features/ops/api';
import { apiRequest } from '@/lib/api-client';

// The Overview (F-037).

const stageStatus = z.enum(['ready', 'notCollected', 'notAvailable']);

export const overviewSchema = z.object({
  connectionId: z.uuid(),
  freshness: z.array(collectionFreshnessSchema),
  queue: z.object({
    status: stageStatus,
    asOf: z.string().nullable(),
    queued: z.number(),
    p95WaitSeconds: z.number().nullable(),
  }),
  agents: z.object({
    status: stageStatus,
    asOf: z.string().nullable(),
    online: z.number(),
    busy: z.number(),
    idle: z.number(),
    offline: z.number(),
  }),
  running: z.object({ status: stageStatus, asOf: z.string().nullable(), running: z.number() }),
  results: z.object({
    status: stageStatus,
    asOf: z.string().nullable(),
    succeededLastHour: z.number(),
    failedLastHour: z.number(),
    finished24h: z.number(),
    failed24h: z.number(),
    successRate24h: z.number().nullable(),
  }),
  checks: z.array(
    z.object({
      id: z.string(),
      label: z.string(),
      status: z.enum(['ok', 'warning', 'unknown']),
      value: z.string(),
      reason: z.string().nullable(),
    }),
  ),
  platform: z.object({ status: z.enum(['up', 'degraded', 'down', 'unknown']), asOf: z.string().nullable() }),
  productionDeployments: z.object({ value: z.number().nullable(), asOf: z.string().nullable() }),
  changeFailureRate: z.object({
    setUp: z.boolean(),
    rate: z.number().nullable(),
    asOf: z.string().nullable(),
  }),
  openPullRequests: z.object({ value: z.number().nullable(), asOf: z.string().nullable() }),
});

export type OverviewResponse = z.infer<typeof overviewSchema>;
export type OverviewCheck = OverviewResponse['checks'][number];
export type StageStatus = z.infer<typeof stageStatus>;

/** The Overview (GET /api/ops/overview), read again every 30 seconds. */
export function useOverview(connectionId: string | undefined) {
  return useQuery({
    queryKey: ['overview', connectionId],
    queryFn: ({ signal }) =>
      apiRequest(
        `/api/ops/overview?${new URLSearchParams({ connectionId: connectionId ?? '' }).toString()}`,
        {
          schema: overviewSchema,
          signal,
        },
      ),
    enabled: connectionId !== undefined,
    refetchInterval: 30_000,
    staleTime: 15_000,
    placeholderData: (previous) => previous,
  });
}

// The platform inventory band (F-076).

const inventoryFigure = z.object({
  status: z.enum(['ready', 'notCollected', 'notPermitted', 'notAvailable']),
  asOf: z.string().nullable(),
  value: z.number().nullable(),
  since: z.string().nullable(),
});

const collectionCounts = z.object({
  teamProjects: inventoryFigure,
  activeTeamProjects: inventoryFigure,
  buildPipelines: inventoryFigure,
  releasePipelines: inventoryFigure,
  repositories: inventoryFigure,
  workItems: inventoryFigure,
  testCases: inventoryFigure,
  pipelineRuns30d: inventoryFigure,
  pullRequestsMerged30d: inventoryFigure,
  testRuns30d: inventoryFigure,
  testPassRate30d: z.number().nullable(),
  activeUsers30d: inventoryFigure,
  deployments30d: inventoryFigure,
});

export const inventorySchema = z.object({
  connectionId: z.uuid(),
  collections: z.number(),
  collectionsAnswering: z.number(),
  activeCommitThreshold: z.number(),
  totals: collectionCounts.extend({
    pools: inventoryFigure,
    agents: inventoryFigure,
    agentsOnline: inventoryFigure,
  }),
  byCollection: z.array(
    z.object({ collection: z.string(), answering: z.boolean(), counts: collectionCounts }),
  ),
});

export type InventoryResponse = z.infer<typeof inventorySchema>;
export type InventoryFigure = z.infer<typeof inventoryFigure>;

/**
 * The platform inventory (GET /api/ops/overview/inventory), read again every minute. The key starts with the
 * Overview's, so the live refresh after any collector run (F-026) reaches it.
 */
export function useInventory(connectionId: string | undefined) {
  return useQuery({
    queryKey: ['overview', connectionId, 'inventory'],
    queryFn: ({ signal }) =>
      apiRequest(
        `/api/ops/overview/inventory?${new URLSearchParams({ connectionId: connectionId ?? '' }).toString()}`,
        { schema: inventorySchema, signal },
      ),
    enabled: connectionId !== undefined,
    refetchInterval: 60_000,
    staleTime: 30_000,
    placeholderData: (previous) => previous,
  });
}

// The Overview's live charts (F-070).

const timelinePointSchema = z.object({
  minute: z.string(),
  queued: z.number().nullable(),
  busy: z.number().nullable(),
  idle: z.number().nullable(),
  offline: z.number().nullable(),
  running: z.number().nullable(),
  succeeded: z.number().nullable(),
  failed: z.number().nullable(),
  p95WaitSeconds: z.number().nullable(),
});

export const timelineSchema = z.object({
  connectionId: z.uuid(),
  minutes: z.number(),
  asOf: z.string().nullable(),
  points: z.array(timelinePointSchema),
});

export type TimelinePoint = z.infer<typeof timelinePointSchema>;
export type TimelineResponse = z.infer<typeof timelineSchema>;

/** The last hour, a point per minute (GET /api/ops/overview/timeline), read again every 15 seconds. */
export function useTimeline(connectionId: string | undefined) {
  return useQuery({
    queryKey: ['overview', 'timeline', connectionId],
    queryFn: ({ signal }) =>
      apiRequest(
        `/api/ops/overview/timeline?${new URLSearchParams({ connectionId: connectionId ?? '', minutes: '60' }).toString()}`,
        {
          schema: timelineSchema,
          signal,
        },
      ),
    enabled: connectionId !== undefined,
    refetchInterval: 15_000,
    staleTime: 10_000,
    placeholderData: (previous) => previous,
  });
}
