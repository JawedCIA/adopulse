import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';
import { collectionFreshnessSchema } from '@/features/ops/api';

// The work item counts endpoint (F-040).

export const categoryCountSchema = z.object({ category: z.string(), count: z.number() });

export const stateCountSchema = z.object({ state: z.string(), category: z.string(), count: z.number() });

export const typeCountsSchema = z.object({
  type: z.string(),
  total: z.number(),
  categories: z.array(categoryCountSchema),
  states: z.array(stateCountSchema),
});

export const projectWorkItemsSchema = z.object({
  collection: z.string(),
  project: z.string(),
  total: z.number(),
  complete: z.boolean(),
  /** Where the counts came from (F-044): wiql (the work item scan) or analytics. */
  source: z.string(),
  categories: z.array(categoryCountSchema),
  types: z.array(typeCountsSchema),
});

export const workItemsResponseSchema = z.object({
  connectionId: z.uuid(),
  freshness: z.array(collectionFreshnessSchema),
  projectNames: z.array(z.string()),
  total: z.number(),
  complete: z.boolean(),
  scanned: z.number(),
  /** wiql or analytics when every project shown used it, mixed when they differ, null with no project shown. */
  source: z.string().nullable(),
  categories: z.array(categoryCountSchema),
  projects: z.array(projectWorkItemsSchema),
});

export type CategoryCount = z.infer<typeof categoryCountSchema>;
export type TypeCounts = z.infer<typeof typeCountsSchema>;
export type ProjectWorkItems = z.infer<typeof projectWorkItemsSchema>;
export type WorkItemsResponse = z.infer<typeof workItemsResponseSchema>;

/** Work item counts (GET /api/insights/work-items), for all projects or one. */
export function useWorkItems(connectionId: string | undefined, project: string, collection = '') {
  return useQuery({
    queryKey: ['insights', 'work-items', connectionId, project, collection],
    queryFn: ({ signal }) => {
      const search = new URLSearchParams({ connectionId: connectionId ?? '' });
      if (collection !== '') {
        search.set('collection', collection);
      }
      if (project !== '') {
        search.set('project', project);
      }
      return apiRequest(`/api/insights/work-items?${search.toString()}`, {
        schema: workItemsResponseSchema,
        signal,
      });
    },
    enabled: connectionId !== undefined,
    // Counts change slowly (the job runs every 15 minutes); a minute is plenty.
    refetchInterval: 60_000,
    staleTime: 30_000,
    placeholderData: (previous) => previous,
  });
}
