import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';
import { collectionFreshnessSchema } from '@/features/ops/api';

// The pull requests endpoint (F-043).

export const pullRequestWindows = ['7d', '30d'] as const;
export type PullRequestWindow = (typeof pullRequestWindows)[number];

export const ageBuckets = ['under1d', '1to3d', '3to7d', '7to30d', 'over30d'] as const;

export const openPullRequestSchema = z.object({
  collection: z.string(),
  project: z.string(),
  repository: z.string(),
  pullRequestId: z.number(),
  title: z.string(),
  createdDate: z.string(),
  ageDays: z.number(),
  conflicts: z.boolean(),
  approvals: z.number(),
  rejections: z.number(),
  waitingForAuthor: z.number(),
  requiredWithoutVote: z.number(),
  url: z.string(),
});

export const repositoryPullRequestsSchema = z.object({
  collection: z.string(),
  project: z.string(),
  repository: z.string(),
  open: z.number(),
  oldestOpenDays: z.number().nullable(),
  completed: z.number(),
  medianHoursToComplete: z.number().nullable(),
});

export const pullRequestsResponseSchema = z.object({
  connectionId: z.uuid(),
  freshness: z.array(collectionFreshnessSchema),
  window: z.string(),
  open: z.object({
    total: z.number(),
    drafts: z.number(),
    conflicts: z.number(),
    waitingOnReviewers: z.number(),
    changesRequested: z.number(),
    ages: z.array(z.object({ bucket: z.string(), count: z.number() })),
  }),
  closed: z.object({
    completed: z.number(),
    abandoned: z.number(),
    medianHoursToComplete: z.number().nullable(),
    p90HoursToComplete: z.number().nullable(),
  }),
  repositories: z.array(repositoryPullRequestsSchema),
  oldest: z.array(openPullRequestSchema),
  projects: z.array(z.string()),
  repositoryChoices: z.array(z.object({ project: z.string(), repository: z.string() })),
});

export type OpenPullRequest = z.infer<typeof openPullRequestSchema>;
export type RepositoryPullRequests = z.infer<typeof repositoryPullRequestsSchema>;
export type PullRequestsResponse = z.infer<typeof pullRequestsResponseSchema>;

export type PullRequestFilters = { window: PullRequestWindow; project: string; repository: string };

/** Pull request health (GET /api/insights/pull-requests) for the window and filters. */
export function usePullRequests(
  connectionId: string | undefined,
  filters: PullRequestFilters,
  collection = '',
) {
  return useQuery({
    queryKey: [
      'insights',
      'pull-requests',
      connectionId,
      filters.window,
      filters.project,
      filters.repository,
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
      if (filters.repository !== '') {
        search.set('repository', filters.repository);
      }
      return apiRequest(`/api/insights/pull-requests?${search.toString()}`, {
        schema: pullRequestsResponseSchema,
        signal,
      });
    },
    enabled: connectionId !== undefined,
    // The pull requests collector runs every 5 minutes; the page refreshes every minute.
    refetchInterval: 60_000,
    staleTime: 30_000,
    placeholderData: (previous) => previous,
  });
}
