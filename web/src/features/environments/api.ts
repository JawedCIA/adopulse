import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { collectionFreshnessSchema } from '@/features/ops/api';
import { apiRequest } from '@/lib/api-client';

// Deployments per environment (F-067).

export const environmentWindows = ['30d', '90d'] as const;
export type EnvironmentWindow = (typeof environmentWindows)[number];

/** All, YAML environments only, or classic release stages only. */
export const environmentKinds = ['all', 'yaml', 'release'] as const;
export type EnvironmentKind = (typeof environmentKinds)[number];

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
});

export type EnvironmentFlow = z.infer<typeof flowSchema>;
export type EnvironmentSummary = z.infer<typeof environmentSchema>;
export type EnvironmentNameSummary = z.infer<typeof environmentNameSchema>;
export type EnvironmentsResponse = z.infer<typeof environmentsSchema>;

/** Deployments per environment (GET /api/insights/environments). */
export function useEnvironments(
  connectionId: string | undefined,
  window: EnvironmentWindow,
  filters: { collection: string; project: string; environment: string; kind: EnvironmentKind },
) {
  const { collection, project, environment } = filters;
  const kind = filters.kind === 'all' ? '' : filters.kind;
  const query = new URLSearchParams({
    connectionId: connectionId ?? '',
    ...Object.fromEntries(
      Object.entries({ window, collection, project, environment, kind }).filter(([, value]) => value !== ''),
    ),
  }).toString();
  return useQuery({
    queryKey: ['environments', connectionId, window, collection, project, environment, kind],
    queryFn: ({ signal }) =>
      apiRequest(`/api/insights/environments?${query}`, { schema: environmentsSchema, signal }),
    enabled: connectionId !== undefined,
    refetchInterval: 60_000,
    staleTime: 30_000,
    placeholderData: (previous) => previous,
  });
}
