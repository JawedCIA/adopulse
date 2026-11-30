import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';
import { collectionFreshnessSchema } from '@/features/ops/api';

// The running pipelines endpoint (F-032).

export const pipelineStageSchema = z.object({
  name: z.string(),
  order: z.number(),
  state: z.string(),
  result: z.string().nullable(),
});

export const runningPipelineSchema = z.object({
  collection: z.string(),
  project: z.string(),
  definitionId: z.number(),
  pipelineName: z.string(),
  buildId: z.number(),
  buildNumber: z.string(),
  startTime: z.string().nullable(),
  elapsedSeconds: z.number().nullable(),
  typicalSeconds: z.number().nullable(),
  stuck: z.boolean(),
  url: z.string(),
  stages: z.array(pipelineStageSchema),
});

export const runningPipelinesResponseSchema = z.object({
  connectionId: z.uuid(),
  freshness: z.array(collectionFreshnessSchema),
  projects: z.array(z.string()),
  runs: z.array(runningPipelineSchema),
});

export type PipelineStage = z.infer<typeof pipelineStageSchema>;
export type RunningPipeline = z.infer<typeof runningPipelineSchema>;
export type RunningPipelinesResponse = z.infer<typeof runningPipelinesResponseSchema>;

/** Pipeline runs in progress (GET /api/ops/runs/running), for all projects or one. */
export function useRunningPipelines(connectionId: string | undefined, project: string, collection = '') {
  return useQuery({
    queryKey: ['ops', 'running-pipelines', connectionId, project, collection],
    queryFn: ({ signal }) => {
      const search = new URLSearchParams({ connectionId: connectionId ?? '' });
      if (collection !== '') {
        search.set('collection', collection);
      }
      if (project !== '') {
        search.set('project', project);
      }
      return apiRequest(`/api/ops/runs/running?${search.toString()}`, {
        schema: runningPipelinesResponseSchema,
        signal,
      });
    },
    enabled: connectionId !== undefined,
    // Live push arrives with F-026; until then the page refreshes every 15 seconds.
    refetchInterval: 15_000,
    staleTime: 10_000,
    // Keep the last list on screen while another project loads.
    placeholderData: (previous) => previous,
  });
}
