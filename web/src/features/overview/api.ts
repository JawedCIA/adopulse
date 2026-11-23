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
