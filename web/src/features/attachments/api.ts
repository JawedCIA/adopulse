import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';
import { collectionFreshnessSchema } from '@/features/ops/api';

// The attachments endpoint (F-041).

export const attachmentWindows = ['7d', '30d'] as const;
export type AttachmentWindow = (typeof attachmentWindows)[number];

export const recentAttachmentsSchema = z.object({
  collection: z.string(),
  project: z.string(),
  workItemId: z.number(),
  type: z.string(),
  isTestCase: z.boolean(),
  title: z.string(),
  attachments: z.number(),
  bytes: z.number(),
  lastAttached: z.string(),
  fileNames: z.array(z.string()),
  url: z.string(),
});

export const attachmentsResponseSchema = z.object({
  connectionId: z.uuid(),
  freshness: z.array(collectionFreshnessSchema),
  window: z.string(),
  summary: z.object({
    attachments: z.number(),
    bytes: z.number(),
    workItems: z.number(),
    testCases: z.number(),
  }),
  types: z.array(
    z.object({ type: z.string(), isTestCase: z.boolean(), attachments: z.number(), bytes: z.number() }),
  ),
  days: z.array(z.object({ date: z.string(), attachments: z.number(), bytes: z.number() })),
  recent: z.array(recentAttachmentsSchema),
  projects: z.array(z.string()),
});

export type RecentAttachments = z.infer<typeof recentAttachmentsSchema>;
export type AttachmentsResponse = z.infer<typeof attachmentsResponseSchema>;

export type AttachmentFilters = { window: AttachmentWindow; project: string; testCases: boolean };

/** Recently attached files (GET /api/insights/attachments) for the window and filters. */
export function useAttachments(connectionId: string | undefined, filters: AttachmentFilters) {
  return useQuery({
    queryKey: ['insights', 'attachments', connectionId, filters.window, filters.project, filters.testCases],
    queryFn: ({ signal }) => {
      const search = new URLSearchParams({ connectionId: connectionId ?? '', window: filters.window });
      if (filters.project !== '') {
        search.set('project', filters.project);
      }
      if (filters.testCases) {
        search.set('testCases', 'true');
      }
      return apiRequest(`/api/insights/attachments?${search.toString()}`, {
        schema: attachmentsResponseSchema,
        signal,
      });
    },
    enabled: connectionId !== undefined,
    // The attachments collector runs every 15 minutes; the page refreshes every minute.
    refetchInterval: 60_000,
    staleTime: 30_000,
    placeholderData: (previous) => previous,
  });
}

const units = ['B', 'KB', 'MB', 'GB', 'TB'];

/** A size in bytes, short: 980 B, 1.4 KB, 12 MB. */
export function formatBytes(bytes: number): string {
  let value = Math.max(0, bytes);
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit += 1;
  }
  const digits = unit === 0 || value >= 10 ? 0 : 1;
  return `${new Intl.NumberFormat('en', { maximumFractionDigits: digits }).format(value)} ${units[unit] ?? 'B'}`;
}
