import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';
import { collectionFreshnessSchema } from '@/features/ops/api';

// Trends and DORA metrics (F-060).

export const doraWindows = ['30d', '90d'] as const;
export type DoraWindow = (typeof doraWindows)[number];

const figuresSchema = z.object({
  deployments: z.number(),
  finishedRuns: z.number(),
  deploymentsPerWeek: z.number().nullable(),
  changeFailureRate: z.number().nullable(),
  timeToRestoreHours: z.number().nullable(),
  notRestored: z.number(),
  pullRequestCycleTimeHours: z.number().nullable(),
});

export const doraSchema = z.object({
  connectionId: z.uuid(),
  freshness: z.array(collectionFreshnessSchema),
  window: z.string(),
  status: z.enum(['ready', 'notSetUp']),
  current: figuresSchema,
  previous: figuresSchema,
  pipelines: z.array(z.string()),
  projects: z.array(z.string()),
});

export const trendWeekSchema = z.object({
  start: z.string(),
  runs: z.number(),
  runSuccessRate: z.number().nullable(),
  medianRunMinutes: z.number().nullable(),
  deployments: z.number(),
  deploymentFailureRate: z.number().nullable(),
  testPassRate: z.number().nullable(),
  pullRequestsOpened: z.number(),
  pullRequestsCompleted: z.number(),
  pullRequestCycleTimeHours: z.number().nullable(),
});

export const trendsSchema = z.object({
  connectionId: z.uuid(),
  freshness: z.array(collectionFreshnessSchema),
  weeks: z.array(trendWeekSchema),
  deploymentsSetUp: z.boolean(),
  projects: z.array(z.string()),
});

export const deploymentPipelinesSchema = z.object({
  connectionId: z.uuid(),
  version: z.string(),
  pipelines: z.array(
    z.object({
      collection: z.string(),
      project: z.string(),
      definitionId: z.number(),
      name: z.string(),
      marked: z.boolean(),
      lastRun: z.string().nullable(),
    }),
  ),
});

export type DoraFigures = z.infer<typeof figuresSchema>;
export type DoraResponse = z.infer<typeof doraSchema>;
export type TrendWeek = z.infer<typeof trendWeekSchema>;
export type TrendsResponse = z.infer<typeof trendsSchema>;
export type DeploymentPipelines = z.infer<typeof deploymentPipelinesSchema>;

function query(connectionId: string | undefined, values: Record<string, string>) {
  return new URLSearchParams({
    connectionId: connectionId ?? '',
    ...Object.fromEntries(Object.entries(values).filter(([, value]) => value !== '')),
  }).toString();
}

/** DORA metrics (GET /api/insights/dora). */
export function useDora(
  connectionId: string | undefined,
  window: DoraWindow,
  project: string,
  collection = '',
) {
  return useQuery({
    queryKey: ['trends', 'dora', connectionId, window, project, collection],
    queryFn: ({ signal }) =>
      apiRequest(`/api/insights/dora?${query(connectionId, { window, project, collection })}`, {
        schema: doraSchema,
        signal,
      }),
    enabled: connectionId !== undefined,
    refetchInterval: 60_000,
    staleTime: 30_000,
    placeholderData: (previous) => previous,
  });
}

/** Weekly trends (GET /api/insights/trends), 13 weeks. */
export function useTrends(connectionId: string | undefined, project: string, collection = '') {
  return useQuery({
    queryKey: ['trends', 'weekly', connectionId, project, collection],
    queryFn: ({ signal }) =>
      apiRequest(`/api/insights/trends?${query(connectionId, { weeks: '13', project, collection })}`, {
        schema: trendsSchema,
        signal,
      }),
    enabled: connectionId !== undefined,
    refetchInterval: 60_000,
    staleTime: 30_000,
    placeholderData: (previous) => previous,
  });
}

const pipelinesPath = '/api/admin/trends/deployment-pipelines';

/** The deployment pipeline set (Admin only). */
export function useDeploymentPipelines(connectionId: string | undefined, enabled: boolean) {
  return useQuery({
    queryKey: ['trends', 'deployment-pipelines', connectionId],
    queryFn: ({ signal }) =>
      apiRequest(`${pipelinesPath}?${query(connectionId, {})}`, {
        schema: deploymentPipelinesSchema,
        signal,
      }),
    enabled: connectionId !== undefined && enabled,
  });
}

export type PipelineRef = { collection: string; project: string; definitionId: number };

/** Saves the deployment pipeline set; the DORA figures and trends are read again afterwards. */
export function useSaveDeploymentPipelines(connectionId: string | undefined) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: ({ version, pipelines }: { version: string; pipelines: PipelineRef[] }) =>
      apiRequest(`${pipelinesPath}?${query(connectionId, {})}`, {
        method: 'PUT',
        body: { version, pipelines },
        schema: deploymentPipelinesSchema,
      }),
    onSuccess: async () => {
      await client.invalidateQueries({ queryKey: ['trends'] });
    },
  });
}

/** Hours, short: 45 min, 13 h, 2.5 d. */
export function formatHours(hours: number | null): string {
  if (hours === null) {
    return '–';
  }
  const number = new Intl.NumberFormat('en', { maximumFractionDigits: 1 });
  if (hours < 1) {
    return `${String(Math.round(hours * 60))} min`;
  }
  return hours < 48 ? `${number.format(hours)} h` : `${number.format(hours / 24)} d`;
}

/** A share as a percentage, or a dash. */
export function formatRate(rate: number | null): string {
  return rate === null
    ? '–'
    : `${new Intl.NumberFormat('en', { maximumFractionDigits: 1 }).format(rate * 100)}%`;
}
