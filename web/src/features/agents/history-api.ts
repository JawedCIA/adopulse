import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';

// The Agents page's history (F-084): agents per state over time, and each agent's load.

export const historyRanges = ['1h', '24h', '7d'] as const;
export type HistoryRange = (typeof historyRanges)[number];

export const historyRangeText: Record<HistoryRange, string> = {
  '1h': 'hour',
  '24h': '24 hours',
  '7d': '7 days',
};

export const agentTimelineSliceSchema = z.object({
  start: z.string(),
  busy: z.number().nullable(),
  idle: z.number().nullable(),
  offline: z.number().nullable(),
  disabled: z.number().nullable(),
});

export const agentTimelineResponseSchema = z.object({
  connectionId: z.uuid(),
  range: z.enum(historyRanges),
  poolId: z.number().nullable(),
  sliceSeconds: z.number(),
  from: z.string(),
  to: z.string(),
  asOf: z.string().nullable(),
  slices: z.array(agentTimelineSliceSchema),
});

export const agentLoadSchema = z.object({
  poolId: z.number(),
  poolName: z.string(),
  agentId: z.number(),
  agentName: z.string(),
  jobs: z.number(),
  busyShare: z.number().nullable(),
});

export const agentLoadResponseSchema = z.object({
  connectionId: z.uuid(),
  range: z.enum(historyRanges),
  poolId: z.number().nullable(),
  from: z.string(),
  to: z.string(),
  jobs: z.number(),
  notRecorded: z.number(),
  agents: z.array(agentLoadSchema),
});

export type AgentTimelineSlice = z.infer<typeof agentTimelineSliceSchema>;
export type AgentTimelineResponse = z.infer<typeof agentTimelineResponseSchema>;
export type AgentLoad = z.infer<typeof agentLoadSchema>;
export type AgentLoadResponse = z.infer<typeof agentLoadResponseSchema>;

function search(
  connectionId: string | undefined,
  range: HistoryRange,
  pool: { poolId: number } | undefined,
): string {
  const params = new URLSearchParams({ connectionId: connectionId ?? '', range });
  if (pool !== undefined) {
    params.set('poolId', String(pool.poolId));
  }
  return params.toString();
}

/** Busy, idle, offline, and disabled agents per slice (GET /api/ops/agents/timeline), for all pools or one. */
export function useAgentsTimeline(
  connectionId: string | undefined,
  range: HistoryRange,
  pool?: { poolId: number },
) {
  return useQuery({
    queryKey: ['ops', 'agents-timeline', connectionId, range, pool?.poolId],
    queryFn: ({ signal }) =>
      apiRequest(`/api/ops/agents/timeline?${search(connectionId, range, pool)}`, {
        schema: agentTimelineResponseSchema,
        signal,
      }),
    enabled: connectionId !== undefined,
    refetchInterval: 60_000,
    staleTime: 10_000,
    // Keep the last chart on screen while another range or pool loads.
    placeholderData: (previous) => previous,
  });
}

/** Jobs and busy share per agent (GET /api/ops/agents/load), for all pools or one. */
export function useAgentsLoad(
  connectionId: string | undefined,
  range: HistoryRange,
  pool?: { poolId: number },
) {
  return useQuery({
    queryKey: ['ops', 'agents-load', connectionId, range, pool?.poolId],
    queryFn: ({ signal }) =>
      apiRequest(`/api/ops/agents/load?${search(connectionId, range, pool)}`, {
        schema: agentLoadResponseSchema,
        signal,
      }),
    enabled: connectionId !== undefined,
    refetchInterval: 60_000,
    staleTime: 10_000,
    placeholderData: (previous) => previous,
  });
}
