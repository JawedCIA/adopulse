import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';
import { collectionFreshnessSchema } from '@/features/ops/api';

// The tests endpoint (F-042).

export const testWindows = ['7d', '30d'] as const;
export type TestWindow = (typeof testWindows)[number];

const summarySchema = z.object({
  runs: z.number(),
  total: z.number(),
  passed: z.number(),
  failed: z.number(),
  notApplicable: z.number(),
  passRate: z.number().nullable(),
});

export const pipelineTestsSchema = z.object({
  collection: z.string(),
  project: z.string(),
  definitionId: z.number(),
  pipelineName: z.string(),
  runs: z.number(),
  total: z.number(),
  passed: z.number(),
  failed: z.number(),
  passRate: z.number().nullable(),
});

export const trendPointSchema = z.object({
  date: z.string(),
  runs: z.number(),
  passRate: z.number().nullable(),
});

export const flakyTestSchema = z.object({
  collection: z.string(),
  project: z.string(),
  pipelineName: z.string(),
  testName: z.string(),
  containerName: z.string(),
  passed: z.number(),
  failed: z.number(),
  flakiness: z.number(),
  flakyMarks: z.number(),
});

export const testsResponseSchema = z.object({
  connectionId: z.uuid(),
  freshness: z.array(collectionFreshnessSchema),
  window: z.string(),
  summary: summarySchema,
  pipelines: z.array(pipelineTestsSchema),
  trend: z.array(trendPointSchema),
  flaky: z.object({ available: z.boolean(), count: z.number(), tests: z.array(flakyTestSchema) }),
  projects: z.array(z.string()),
  pipelineChoices: z.array(
    z.object({ project: z.string(), definitionId: z.number(), pipelineName: z.string() }),
  ),
});

export type PipelineTests = z.infer<typeof pipelineTestsSchema>;
export type TrendPoint = z.infer<typeof trendPointSchema>;
export type FlakyTest = z.infer<typeof flakyTestSchema>;
export type TestsResponse = z.infer<typeof testsResponseSchema>;

export type TestFilters = { window: TestWindow; project: string; definition: string };

/** Test pass rates and flaky tests (GET /api/insights/tests) for the window and filters. */
export function useTests(connectionId: string | undefined, filters: TestFilters, collection = '') {
  return useQuery({
    queryKey: [
      'insights',
      'tests',
      connectionId,
      filters.window,
      filters.project,
      filters.definition,
      collection,
    ],
    queryFn: ({ signal }) => {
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
      return apiRequest(`/api/insights/tests?${search.toString()}`, { schema: testsResponseSchema, signal });
    },
    enabled: connectionId !== undefined,
    // The tests collector runs every 5 minutes; the page refreshes every minute.
    refetchInterval: 60_000,
    staleTime: 30_000,
    placeholderData: (previous) => previous,
  });
}
