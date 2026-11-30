import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';
import { collectionFreshnessSchema } from '@/features/ops/api';

// The platform health endpoint (F-051).

export const platformWindows = ['1h', '24h', '7d'] as const;
export type PlatformWindow = (typeof platformWindows)[number];

const totals = {
  requests: z.number(),
  errors: z.number(),
  errorRate: z.number(),
  throttled: z.number(),
  circuitOpen: z.number(),
  p50Ms: z.number().nullable(),
  p95Ms: z.number().nullable(),
  maxMs: z.number().nullable(),
};

export const platformAreaSchema = z.object({ area: z.string(), ...totals });

export const platformPointSchema = z.object({
  start: z.string(),
  requests: z.number(),
  errors: z.number(),
  p50Ms: z.number().nullable(),
  p95Ms: z.number().nullable(),
  availability: z.number().nullable(),
});

export const platformHealthSchema = z.object({
  connectionId: z.uuid(),
  freshness: z.array(collectionFreshnessSchema),
  window: z.string(),
  status: z.enum(['up', 'degraded', 'down', 'unknown']),
  reasons: z.array(z.string()),
  availability: z.number().nullable(),
  checks: z.number(),
  failedChecks: z.number(),
  lastContact: z.string().nullable(),
  breaker: z.enum(['closed', 'open', 'unknown']),
  overall: z.object(totals),
  areas: z.array(platformAreaSchema),
  timeline: z.array(platformPointSchema),
  stuckProjects: z.array(
    z.object({ collection: z.string(), name: z.string(), state: z.string(), lastUpdateTime: z.string() }),
  ),
  probedAt: z.string().nullable(),
  probeAreas: z.array(z.object({ area: z.string(), status: z.string() })),
});

export type PlatformArea = z.infer<typeof platformAreaSchema>;
export type PlatformPoint = z.infer<typeof platformPointSchema>;
export type PlatformHealth = z.infer<typeof platformHealthSchema>;

/** Platform health (GET /api/platform/health) for the window. */
export function usePlatformHealth(connectionId: string | undefined, window: PlatformWindow, collection = '') {
  return useQuery({
    queryKey: ['platform', 'health', connectionId, window, collection],
    queryFn: ({ signal }) =>
      apiRequest(
        `/api/platform/health?${new URLSearchParams({
          connectionId: connectionId ?? '',
          window,
          ...(collection === '' ? {} : { collection }),
        }).toString()}`,
        { schema: platformHealthSchema, signal },
      ),
    enabled: connectionId !== undefined,
    // The platform job checks every minute; the page refreshes every 30 seconds.
    refetchInterval: 30_000,
    staleTime: 15_000,
    placeholderData: (previous) => previous,
  });
}

/** A duration in milliseconds, short: 240 ms, 2.4 s. */
export function formatMs(ms: number | null): string {
  if (ms === null) {
    return '–';
  }
  return ms < 1000
    ? `${String(Math.round(ms))} ms`
    : `${new Intl.NumberFormat('en', { maximumFractionDigits: 1 }).format(ms / 1000)} s`;
}

/** A share as a percentage: 99.5%, 100%. */
export function formatShare(share: number | null): string {
  if (share === null) {
    return '–';
  }
  return `${new Intl.NumberFormat('en', { maximumFractionDigits: 1 }).format(share * 100)}%`;
}

const areaNames: Record<string, string> = {
  core: 'Projects',
  distributedtask: 'Agents and queues',
  build: 'Builds',
  wit: 'Work items',
  test: 'Tests',
  git: 'Git',
  analytics: 'Analytics',
  other: 'Other',
};

/** A readable name for an API area. */
export function areaName(area: string): string {
  return areaNames[area] ?? area;
}
