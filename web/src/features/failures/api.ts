import { useInfiniteQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';
import { collectionFreshnessSchema } from '@/features/ops/api';

// The failed runs endpoint (F-033).

export const failureWindows = ['24h', '7d'] as const;
export type FailureWindow = (typeof failureWindows)[number];

export const failedRunSchema = z.object({
  collection: z.string(),
  project: z.string(),
  definitionId: z.number(),
  pipelineName: z.string(),
  buildId: z.number(),
  buildNumber: z.string(),
  finishTime: z.string(),
  durationSeconds: z.number().nullable(),
  /** pending (not read yet), read, or unavailable. */
  details: z.string(),
  failedStage: z.string().nullable(),
  failedJob: z.string().nullable(),
  failedTask: z.string().nullable(),
  message: z.string().nullable(),
  url: z.string(),
});

export const failingPipelineSchema = z.object({
  collection: z.string(),
  project: z.string(),
  definitionId: z.number(),
  pipelineName: z.string(),
  failed: z.number(),
  completed: z.number(),
});

export const failingTaskSchema = z.object({ task: z.string(), failed: z.number() });

export const failedRunsResponseSchema = z.object({
  connectionId: z.uuid(),
  freshness: z.array(collectionFreshnessSchema),
  window: z.string(),
  summary: z.object({
    failed: z.number(),
    completed: z.number(),
    failureRate: z.number().nullable(),
    topPipelines: z.array(failingPipelineSchema),
    topTasks: z.array(failingTaskSchema),
  }),
  runs: z.array(failedRunSchema),
  nextCursor: z.string().nullable(),
  projects: z.array(z.string()),
  pipelines: z.array(z.object({ project: z.string(), definitionId: z.number(), pipelineName: z.string() })),
});

export type FailedRun = z.infer<typeof failedRunSchema>;
export type FailingPipeline = z.infer<typeof failingPipelineSchema>;
export type FailingTask = z.infer<typeof failingTaskSchema>;
export type FailedRunsResponse = z.infer<typeof failedRunsResponseSchema>;

export type FailureFilters = { window: FailureWindow; project: string; definition: string };

/**
 * Failed runs (GET /api/ops/runs/failed) for the window and filters, a page at a time: the first page carries
 * the summary and the filter choices, and "Load more" follows each page's cursor.
 */
export function useFailedRuns(connectionId: string | undefined, filters: FailureFilters, collection = '') {
  return useInfiniteQuery({
    queryKey: [
      'ops',
      'failed-runs',
      connectionId,
      filters.window,
      filters.project,
      filters.definition,
      collection,
    ],
    initialPageParam: null as string | null,
    queryFn: ({ pageParam, signal }) => {
      const search = new URLSearchParams({ connectionId: connectionId ?? '', window: filters.window });
      if (collection !== '') {
        search.set('collection', collection);
      }
      if (filters.project !== '') {
        search.set('project', filters.project);
      }
      if (filters.definition !== '') {
        search.set('definition', filters.definition);
      }
      if (pageParam !== null) {
        search.set('cursor', pageParam);
      }
      return apiRequest(`/api/ops/runs/failed?${search.toString()}`, {
        schema: failedRunsResponseSchema,
        signal,
      });
    },
    getNextPageParam: (last) => last.nextCursor,
    enabled: connectionId !== undefined,
    // Live push arrives with F-026; until then the page refreshes every minute, like the builds collector.
    refetchInterval: 60_000,
    staleTime: 30_000,
    placeholderData: (previous) => previous,
  });
}
