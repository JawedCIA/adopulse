import { useInfiniteQuery, useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { collectionFreshnessSchema } from '@/features/ops/api';
import { apiRequest } from '@/lib/api-client';

// The tasks each pipeline uses (F-085).

const taskMajorVersionSchema = z.object({ major: z.string(), pipelines: z.number() });

const taskSummarySchema = z.object({
  taskId: z.uuid(),
  name: z.string(),
  pipelines: z.number(),
  versions: z.array(taskMajorVersionSchema),
  lastSeen: z.string(),
});

const taskPipelineSchema = z.object({
  collection: z.string(),
  project: z.string(),
  definitionId: z.number(),
  pipelineName: z.string(),
});

export const tasksResponseSchema = z.object({
  connectionId: z.uuid(),
  freshness: z.array(collectionFreshnessSchema),
  retentionDays: z.number(),
  pipelineCount: z.number(),
  tasks: z.array(taskSummarySchema),
  pipelines: z.array(taskPipelineSchema),
});

const taskUsageRowSchema = z.object({
  collection: z.string(),
  project: z.string(),
  definitionId: z.number(),
  pipelineName: z.string(),
  taskId: z.uuid(),
  taskName: z.string(),
  taskVersion: z.string(),
  buildId: z.number(),
  buildNumber: z.string(),
  finishTime: z.string(),
  runUrl: z.string(),
});

export const taskUsageResponseSchema = z.object({
  connectionId: z.uuid(),
  rows: z.array(taskUsageRowSchema),
  nextCursor: z.string().nullable(),
});

export type TaskSummary = z.infer<typeof taskSummarySchema>;
export type TaskPipeline = z.infer<typeof taskPipelineSchema>;
export type TasksResponse = z.infer<typeof tasksResponseSchema>;
export type TaskUsageRow = z.infer<typeof taskUsageRowSchema>;

/** Every task the pipelines use (GET /api/ops/tasks), most used first. */
export function useTasks(connectionId: string | undefined, collection: string) {
  const search = new URLSearchParams({ connectionId: connectionId ?? '' });
  if (collection !== '') {
    search.set('collection', collection);
  }
  return useQuery({
    queryKey: ['ops', 'tasks', connectionId, collection],
    queryFn: ({ signal }) =>
      apiRequest(`/api/ops/tasks?${search.toString()}`, { schema: tasksResponseSchema, signal }),
    enabled: connectionId !== undefined,
    // The collector reads a pipeline's tasks at most every few hours; a minute is plenty.
    refetchInterval: 60_000,
    staleTime: 30_000,
    placeholderData: (previous) => previous,
  });
}

/**
 * The pipelines of one task, or the tasks of one pipeline (GET /api/ops/tasks/usage), a page at a time; "Load more"
 * follows each page's cursor.
 */
export function useTaskUsage(
  connectionId: string | undefined,
  collection: string,
  filter: { taskId: string } | { definitionId: number } | undefined,
) {
  const key =
    filter === undefined
      ? ''
      : 'taskId' in filter
        ? `task:${filter.taskId}`
        : `pipeline:${String(filter.definitionId)}`;
  return useInfiniteQuery({
    queryKey: ['ops', 'task-usage', connectionId, collection, key],
    initialPageParam: null as string | null,
    queryFn: ({ pageParam, signal }) => {
      const search = new URLSearchParams({ connectionId: connectionId ?? '' });
      if (collection !== '') {
        search.set('collection', collection);
      }
      if (filter !== undefined && 'taskId' in filter) {
        search.set('taskId', filter.taskId);
      }
      if (filter !== undefined && 'definitionId' in filter) {
        search.set('definitionId', String(filter.definitionId));
      }
      if (pageParam !== null) {
        search.set('cursor', pageParam);
      }
      return apiRequest(`/api/ops/tasks/usage?${search.toString()}`, {
        schema: taskUsageResponseSchema,
        signal,
      });
    },
    getNextPageParam: (last) => last.nextCursor,
    enabled: connectionId !== undefined && filter !== undefined,
    refetchInterval: 60_000,
    staleTime: 30_000,
  });
}
