import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';
import { collectionFreshnessSchema } from '@/features/ops/api';

// Who was active (F-050): counts for everyone, names for Admins only.

export const usageWindows = ['7d', '30d'] as const;
export type UsageWindow = (typeof usageWindows)[number];

export const usageSchema = z.object({
  connectionId: z.uuid(),
  freshness: z.array(collectionFreshnessSchema),
  window: z.string(),
  activeLast24Hours: z.number(),
  activeLast7Days: z.number(),
  activeLast30Days: z.number(),
  days: z.array(z.object({ date: z.string(), people: z.number() })),
  kinds: z.array(z.object({ kind: z.string(), people: z.number(), actions: z.number() })),
  busiestHour: z.object({ start: z.string(), people: z.number(), actions: z.number() }).nullable(),
  projects: z.array(z.string()),
});

export const usagePeopleSchema = z.object({
  connectionId: z.uuid(),
  window: z.string(),
  people: z.array(
    z.object({
      displayName: z.string(),
      account: z.string(),
      actions: z.number(),
      byKind: z.object({
        workItem: z.number(),
        build: z.number(),
        pullRequest: z.number(),
        push: z.number(),
      }),
      lastActive: z.string(),
    }),
  ),
  truncated: z.boolean(),
  activityLogUrl: z.string(),
});

export type UsageResponse = z.infer<typeof usageSchema>;
export type UsagePeople = z.infer<typeof usagePeopleSchema>;

export type UsageFilters = { window: UsageWindow; project: string };

function search(connectionId: string | undefined, filters: UsageFilters, collection: string) {
  const query = new URLSearchParams({ connectionId: connectionId ?? '', window: filters.window });
  if (collection !== '') {
    query.set('collection', collection);
  }
  if (filters.project !== '') {
    query.set('project', filters.project);
  }
  return query.toString();
}

/** Active people (GET /api/usage): counts only. */
export function useUsage(connectionId: string | undefined, filters: UsageFilters, collection = '') {
  return useQuery({
    queryKey: ['usage', connectionId, filters.window, filters.project, collection],
    queryFn: ({ signal }) =>
      apiRequest(`/api/usage?${search(connectionId, filters, collection)}`, { schema: usageSchema, signal }),
    enabled: connectionId !== undefined,
    // The usage collector runs every 15 minutes; the page refreshes every minute.
    refetchInterval: 60_000,
    staleTime: 30_000,
    placeholderData: (previous) => previous,
  });
}

/** Each active person (GET /api/admin/usage/people): Admins only; the page asks for it only in the Admins' People card. */
export function useUsagePeople(connectionId: string | undefined, filters: UsageFilters, collection = '') {
  return useQuery({
    queryKey: ['usage', 'people', connectionId, filters.window, filters.project, collection],
    queryFn: ({ signal }) =>
      apiRequest(`/api/admin/usage/people?${search(connectionId, filters, collection)}`, {
        schema: usagePeopleSchema,
        signal,
      }),
    enabled: connectionId !== undefined,
    refetchInterval: 60_000,
    staleTime: 30_000,
    placeholderData: (previous) => previous,
  });
}

/** What each kind of activity means, for people. */
export const kindLabel: Record<string, string> = {
  workItem: 'Changed work items',
  build: 'Requested builds',
  pullRequest: 'Opened pull requests',
  push: 'Pushed code',
};
