import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';

export const collectorJobStatusSchema = z.object({
  profileId: z.uuid(),
  profileName: z.string(),
  collection: z.string(),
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
