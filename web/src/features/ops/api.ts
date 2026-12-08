import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';

// The Ops board's read endpoints (F-024). The board itself is built in F-030.

// Agent pools belong to the server, not a collection (F-081): pools, their agents, and the queue carry no
// collection, and their responses hold one freshness entry for the whole connection, with `collection: null`.
export const poolSummarySchema = z.object({
  poolId: z.number(),
  poolName: z.string(),
  total: z.number(),
  online: z.number(),
  offline: z.number(),
  busy: z.number(),
  idle: z.number(),
  disabled: z.number(),
  baselineVersion: z.string().nullable(),
  driftedAgents: z.number(),
});

/** How fresh one collection's data is; `collection` is null for server-wide data such as pools (F-081). */
export const collectionFreshnessSchema = z.object({
  collection: z.string().nullable(),
  asOf: z.string().nullable(),
  collectorState: z.enum(['never', 'ok', 'late', 'failing', 'skipped']),
});

export const poolsResponseSchema = z.object({
  connectionId: z.uuid(),
  freshness: z.array(collectionFreshnessSchema),
  pools: z.array(poolSummarySchema),
});

export const agentSummarySchema = z.object({
  id: z.number(),
  name: z.string(),
  status: z.string(),
  enabled: z.boolean(),
  busy: z.boolean(),
  version: z.string(),
  capturedAt: z.string(),
  currentJobName: z.string().nullable(),
  currentRunName: z.string().nullable(),
  currentJobStartedAt: z.string().nullable(),
  lastJobResult: z.string().nullable(),
  lastJobFinishedAt: z.string().nullable(),
  statusChangedAt: z.string().nullable(),
  versionDrift: z.enum(['older', 'newer']).nullable(),
  /** The operating system family (F-098), from Agent.OS first, then the description. */
  os: z.enum(['windows', 'linux', 'macos', 'other']),
  osDescription: z.string().nullable(),
});

export const agentsResponseSchema = z.object({
  connectionId: z.uuid(),
  poolId: z.number(),
  asOf: z.string().nullable(),
  baselineVersion: z.string().nullable(),
  agents: z.array(agentSummarySchema),
});

export const pooledAgentSchema = agentSummarySchema.extend({
  poolId: z.number(),
  poolName: z.string(),
});

export const allAgentsResponseSchema = z.object({
  connectionId: z.uuid(),
  freshness: z.array(collectionFreshnessSchema),
  agents: z.array(pooledAgentSchema),
});

export type PooledAgent = z.infer<typeof pooledAgentSchema>;
export type AgentOsFamily = PooledAgent['os'];
export type AllAgentsResponse = z.infer<typeof allAgentsResponseSchema>;
export type CollectionFreshness = z.infer<typeof collectionFreshnessSchema>;
export type PoolsResponse = z.infer<typeof poolsResponseSchema>;
export type PoolSummary = z.infer<typeof poolSummarySchema>;
export type AgentSummary = z.infer<typeof agentSummarySchema>;
export type AgentsResponse = z.infer<typeof agentsResponseSchema>;

function query(params: Record<string, string | undefined>): string {
  const search = new URLSearchParams();
  for (const [name, value] of Object.entries(params)) {
    if (value !== undefined) {
      search.set(name, value);
    }
  }
  return search.toString();
}

/** Agent counts per pool for a connection, each server-wide pool once (GET /api/ops/pools, F-081). */
export function usePools(connectionId: string | undefined) {
  return useQuery({
    queryKey: ['ops', 'pools', connectionId],
    queryFn: ({ signal }) =>
      apiRequest(`/api/ops/pools?${query({ connectionId })}`, {
        schema: poolsResponseSchema,
        signal,
      }),
    enabled: connectionId !== undefined,
    // Live push arrives with F-026; until then the board refreshes every 15 seconds.
    refetchInterval: 15_000,
    // Data loaded in the last 10 seconds is reused, so switching back and forth does not refetch.
    staleTime: 10_000,
  });
}

/** Every agent with its pool (GET /api/ops/agents, F-036): one request however many pools there are. */
export function useAllAgents(connectionId: string | undefined) {
  return useQuery({
    queryKey: ['ops', 'all-agents', connectionId],
    queryFn: ({ signal }) =>
      apiRequest(`/api/ops/agents?${query({ connectionId })}`, {
        schema: allAgentsResponseSchema,
        signal,
      }),
    enabled: connectionId !== undefined,
    refetchInterval: 15_000,
    staleTime: 10_000,
  });
}
