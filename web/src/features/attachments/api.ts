import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';
import { collectionFreshnessSchema } from '@/features/ops/api';

// The attachments endpoint (F-041), with each file's real type (F-045).

export const attachmentWindows = ['7d', '30d'] as const;
export type AttachmentWindow = (typeof attachmentWindows)[number];

/** A file with its real type from its first bytes: null until checked; a reason when its name does not fit. */
export const attachedFileSchema = z.object({
  name: z.string(),
  realType: z.string().nullable(),
  realTypeName: z.string().nullable(),
  mismatch: z.string().nullable(),
});

export const recentAttachmentsSchema = z.object({
  collection: z.string(),
  project: z.string(),
  workItemId: z.number(),
  type: z.string(),
  isTestCase: z.boolean(),
  title: z.string(),
  attachments: z.number(),
  bytes: z.number(),
  mismatches: z.number(),
  lastAttached: z.string(),
  files: z.array(attachedFileSchema),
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
    mismatches: z.number(),
    unchecked: z.number(),
  }),
  types: z.array(
    z.object({ type: z.string(), isTestCase: z.boolean(), attachments: z.number(), bytes: z.number() }),
  ),
  days: z.array(z.object({ date: z.string(), attachments: z.number(), bytes: z.number() })),
  recent: z.array(recentAttachmentsSchema),
  projects: z.array(z.string()),
});

export type AttachedFile = z.infer<typeof attachedFileSchema>;
export type RecentAttachments = z.infer<typeof recentAttachmentsSchema>;
export type AttachmentsResponse = z.infer<typeof attachmentsResponseSchema>;

export type AttachmentFilters = {
  window: AttachmentWindow;
  project: string;
  testCases: boolean;
  mismatches: boolean;
};

/** Recently attached files (GET /api/insights/attachments) for the window and filters. */
export function useAttachments(
  connectionId: string | undefined,
  filters: AttachmentFilters,
  collection = '',
) {
  return useQuery({
    queryKey: [
      'insights',
      'attachments',
      connectionId,
      filters.window,
      filters.project,
      filters.testCases,
      filters.mismatches,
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
      if (filters.testCases) {
        search.set('testCases', 'true');
      }
      if (filters.mismatches) {
        search.set('mismatches', 'true');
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
