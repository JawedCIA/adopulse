import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';
import { collectionFreshnessSchema } from '@/features/ops/api';

// The queue endpoints (F-031).

export const poolQueueSchema = z.object({
  collection: z.string(),
  poolId: z.number(),
  poolName: z.string(),
  queued: z.number(),
  running: z.number(),
  oldestQueuedAt: z.string().nullable(),
  longestWaitSeconds: z.number().nullable(),
});

export const queueResponseSchema = z.object({
  connectionId: z.uuid(),
  freshness: z.array(collectionFreshnessSchema),
  pools: z.array(poolQueueSchema),
});

export const waitSliceSchema = z.object({
  start: z.string(),
  jobs: z.number(),
  p50Seconds: z.number().nullable(),
  p95Seconds: z.number().nullable(),
});

export const waitRanges = ['1h', '6h', '24h', '7d'] as const;
export type WaitRange = (typeof waitRanges)[number];

export const waitsResponseSchema = z.object({
  connectionId: z.uuid(),
  range: z.enum(waitRanges),
  poolId: z.number().nullable(),
  sliceSeconds: z.number(),
  from: z.string(),
  to: z.string(),
  jobs: z.number(),
  p50Seconds: z.number().nullable(),
  p95Seconds: z.number().nullable(),
  freshness: z.array(collectionFreshnessSchema),
  slices: z.array(waitSliceSchema),
});

export type PoolQueue = z.infer<typeof poolQueueSchema>;
export type QueueResponse = z.infer<typeof queueResponseSchema>;
export type WaitSlice = z.infer<typeof waitSliceSchema>;
export type WaitsResponse = z.infer<typeof waitsResponseSchema>;

function query(params: Record<string, string | undefined>): string {
  const search = new URLSearchParams();
  for (const [name, value] of Object.entries(params)) {
    if (value !== undefined) {
      search.set(name, value);
    }
  }
  return search.toString();
}

/** Jobs queued and running per pool (GET /api/ops/queue). */
export function useQueue(connectionId: string | undefined, collection = '') {
  return useQuery({
    queryKey: ['ops', 'queue', connectionId, collection],
    queryFn: ({ signal }) =>
      apiRequest(`/api/ops/queue?${query({ connectionId, collection: collection || undefined })}`, {
        schema: queueResponseSchema,
        signal,
      }),
    enabled: connectionId !== undefined,
    // Live push arrives with F-026; until then the board refreshes every 15 seconds.
    refetchInterval: 15_000,
    staleTime: 10_000,
  });
}

/** The wait time chart's slices (GET /api/ops/queue/waits), for all pools or one pool of one collection. */
export function useQueueWaits(
  connectionId: string | undefined,
  range: WaitRange,
  pool?: { collection: string; poolId: number },
  collection = '',
) {
  return useQuery({
    queryKey: ['ops', 'queue-waits', connectionId, range, pool?.collection ?? collection, pool?.poolId],
    queryFn: ({ signal }) =>
      apiRequest(
        `/api/ops/queue/waits?${query({
          connectionId,
          range,
          // A chosen pool names its collection; otherwise the page's Collection filter (F-077), if any.
          collection: pool?.collection ?? (collection || undefined),
          poolId: pool === undefined ? undefined : String(pool.poolId),
        })}`,
        { schema: waitsResponseSchema, signal },
      ),
    enabled: connectionId !== undefined,
    refetchInterval: 60_000,
    staleTime: 10_000,
    // Keep the last chart on screen while another range or pool loads.
    placeholderData: (previous) => previous,
  });
}
