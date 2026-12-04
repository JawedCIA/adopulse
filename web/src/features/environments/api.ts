import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { z } from 'zod';

import { collectionFreshnessSchema } from '@/features/ops/api';
import { apiRequest } from '@/lib/api-client';

// Deployments per environment (F-067).

export const environmentWindows = ['30d', '90d'] as const;
export type EnvironmentWindow = (typeof environmentWindows)[number];

/** All, YAML environments only, or classic release stages only. */
export const environmentKinds = ['all', 'yaml', 'release'] as const;
export type EnvironmentKind = (typeof environmentKinds)[number];

/** The environment tiers in delivery order (F-068). */
export const environmentTiers = ['Development', 'Test', 'Staging', 'Production', 'Other'] as const;
export type EnvironmentTier = (typeof environmentTiers)[number];
const tierSchema = z.enum(environmentTiers);

const lastDeploymentSchema = z.object({
  finishTime: z.string(),
  pipeline: z.string(),
  result: z.string(),
});

const environmentSchema = z.object({
  collection: z.string(),
  project: z.string(),
  kind: z.enum(['yaml', 'release']),
  environmentId: z.number(),
  name: z.string(),
  deployments: z.number(),
  successRate: z.number().nullable(),
  lastDeployment: lastDeploymentSchema.nullable(),
  medianHoursBetween: z.number().nullable(),
  rank: z.number().nullable(),
  releasePipeline: z.string().nullable(),
  tier: tierSchema,
});

const tierSummarySchema = z.object({
  tier: tierSchema,
  environments: z.number(),
  deployments: z.number(),
  successRate: z.number().nullable(),
  weekly: z.array(z.number()),
});

const flowSchema = z.object({
  collection: z.string(),
  project: z.string(),
  kind: z.enum(['yaml', 'release']),
  pipeline: z.string().nullable(),
  orderFromNames: z.boolean(),
  stages: z.array(environmentSchema),
});

const environmentNameSchema = z.object({
  name: z.string(),
  environments: z.number(),
  deployments: z.number(),
  successRate: z.number().nullable(),
  weekly: z.array(z.number()),
});

export const environmentsSchema = z.object({
  connectionId: z.uuid(),
  freshness: z.array(collectionFreshnessSchema),
  window: z.string(),
  environments: z.array(environmentSchema),
  names: z.array(environmentNameSchema),
  weeks: z.array(z.string()),
  environmentNames: z.array(z.string()),
  projects: z.array(z.string()),
  flows: z.array(flowSchema),
  collections: z.array(z.string()),
  tiers: z.array(tierSummarySchema),
});

export const environmentTiersSchema = z.object({
  connectionId: z.uuid(),
  version: z.string(),
  tiers: z.array(tierSchema),
  names: z.array(
    z.object({
      name: z.string(),
      tier: tierSchema,
      defaultTier: tierSchema,
      set: z.boolean(),
      environments: z.number(),
    }),
  ),
});

export type EnvironmentTierSummary = z.infer<typeof tierSummarySchema>;
export type EnvironmentTiers = z.infer<typeof environmentTiersSchema>;

export type EnvironmentFlow = z.infer<typeof flowSchema>;
export type EnvironmentSummary = z.infer<typeof environmentSchema>;
export type EnvironmentNameSummary = z.infer<typeof environmentNameSchema>;
export type EnvironmentsResponse = z.infer<typeof environmentsSchema>;

/** Deployments per environment (GET /api/insights/environments). */
export function useEnvironments(
  connectionId: string | undefined,
  window: EnvironmentWindow,
  filters: { collection: string; project: string; environment: string; kind: EnvironmentKind; tier: string },
) {
  const { collection, project, environment, tier } = filters;
  const kind = filters.kind === 'all' ? '' : filters.kind;
  const query = new URLSearchParams({
    connectionId: connectionId ?? '',
    ...Object.fromEntries(
      Object.entries({ window, collection, project, environment, kind, tier }).filter(
        ([, value]) => value !== '',
      ),
    ),
  }).toString();
  return useQuery({
    queryKey: ['environments', connectionId, window, collection, project, environment, kind, tier],
    queryFn: ({ signal }) =>
      apiRequest(`/api/insights/environments?${query}`, { schema: environmentsSchema, signal }),
    enabled: connectionId !== undefined,
    refetchInterval: 60_000,
    staleTime: 30_000,
    placeholderData: (previous) => previous,
  });
}

const tiersPath = '/api/admin/environments/tiers';

/** The environment tiers of a connection, with each name's tier (Admin only). */
export function useEnvironmentTiers(connectionId: string | undefined, enabled: boolean) {
  return useQuery({
    queryKey: ['environments', 'tiers', connectionId],
    queryFn: ({ signal }) =>
      apiRequest(`${tiersPath}?${new URLSearchParams({ connectionId: connectionId ?? '' }).toString()}`, {
        schema: environmentTiersSchema,
        signal,
      }),
    enabled: connectionId !== undefined && enabled,
  });
}

/** Saves the names whose tier differs from their default; the environments are read again afterwards. */
export function useSaveEnvironmentTiers(connectionId: string | undefined) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: ({ version, names }: { version: string; names: { name: string; tier: EnvironmentTier }[] }) =>
      apiRequest(`${tiersPath}?${new URLSearchParams({ connectionId: connectionId ?? '' }).toString()}`, {
        method: 'PUT',
        body: { version, names },
        schema: environmentTiersSchema,
      }),
    onSuccess: () => client.invalidateQueries({ queryKey: ['environments'] }),
  });
}

// Deployments in progress and waiting (F-088).

const activeDeploymentSchema = z.object({
  collection: z.string(),
  project: z.string(),
  kind: z.enum(['yaml', 'release']),
  environment: z.string(),
  pipeline: z.string(),
  releaseName: z.string().nullable(),
  state: z.enum(['inProgress', 'waiting']),
  operationStatus: z.string().nullable(),
  queueTime: z.string().nullable(),
  startTime: z.string().nullable(),
  capturedAt: z.string(),
});

export const activeDeploymentsSchema = z.object({
  connectionId: z.uuid(),
  freshness: z.array(collectionFreshnessSchema),
  projectsRead: z.number(),
  inProgress: z.number(),
  waiting: z.number(),
  deployments: z.array(activeDeploymentSchema),
});

export type ActiveDeployment = z.infer<typeof activeDeploymentSchema>;
export type ActiveDeploymentsResponse = z.infer<typeof activeDeploymentsSchema>;

/** Deployments in progress and waiting (GET /api/ops/deployments/active); the collector reads them every minute. */
export function useActiveDeployments(connectionId: string | undefined, collection: string) {
  const search = new URLSearchParams({ connectionId: connectionId ?? '' });
  if (collection !== '') {
    search.set('collection', collection);
  }
  return useQuery({
    queryKey: ['ops', 'deployments-active', connectionId, collection],
    queryFn: ({ signal }) =>
      apiRequest(`/api/ops/deployments/active?${search.toString()}`, {
        schema: activeDeploymentsSchema,
        signal,
      }),
    enabled: connectionId !== undefined,
    refetchInterval: 30_000,
    staleTime: 15_000,
    placeholderData: (previous) => previous,
  });
}
