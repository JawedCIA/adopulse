import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';

export const connectionSummarySchema = z.object({ id: z.uuid(), name: z.string() });

export const connectionProfileSchema = z.object({
  id: z.uuid(),
  name: z.string(),
  kind: z.enum(['Server', 'Services']),
  baseUrl: z.string(),
  collections: z.array(z.string()),
  apiVersion: z.string(),
  authMode: z.enum(['Integrated', 'Pat']),
  hasSecret: z.boolean(),
  trustedCaBundlePath: z.string().nullable(),
  capabilities: z.array(z.string()),
  version: z.uuid(),
});

export type ConnectionSummary = z.infer<typeof connectionSummarySchema>;
export type ConnectionProfile = z.infer<typeof connectionProfileSchema>;

/** What the Settings form sends. `secret` is write-only: omit it to keep the saved one. */
export type ConnectionInput = {
  name: string;
  kind: 'Server' | 'Services';
  baseUrl: string;
  collections: string[];
  apiVersion: string;
  authMode: 'Integrated' | 'Pat';
  secret?: string;
  clearSecret?: boolean;
  trustedCaBundlePath?: string;
  version?: string;
};

const summariesKey = ['connections'] as const;
const profilesKey = ['admin', 'connections'] as const;
const adminPath = '/api/admin/connections';

/** Names for the connection selector (any signed-in user). */
export function useConnectionSummaries() {
  return useQuery({
    queryKey: summariesKey,
    queryFn: ({ signal }) =>
      apiRequest('/api/connections', { schema: z.array(connectionSummarySchema), signal }),
  });
}

/** Full profiles for the Settings page (Admin only). */
export function useConnectionProfiles(enabled: boolean) {
  return useQuery({
    queryKey: profilesKey,
    queryFn: ({ signal }) => apiRequest(adminPath, { schema: z.array(connectionProfileSchema), signal }),
    enabled,
  });
}

function useInvalidateConnections() {
  const queryClient = useQueryClient();
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: summariesKey }),
      queryClient.invalidateQueries({ queryKey: profilesKey }),
    ]);
}

export function useSaveConnection() {
  const invalidate = useInvalidateConnections();
  return useMutation({
    mutationFn: ({ id, input }: { id?: string; input: ConnectionInput }) =>
      apiRequest(id === undefined ? adminPath : `${adminPath}/${id}`, {
        method: id === undefined ? 'POST' : 'PUT',
        body: input,
        schema: connectionProfileSchema,
      }),
    onSuccess: invalidate,
  });
}

export function useDeleteConnection() {
  const invalidate = useInvalidateConnections();
  return useMutation({
    mutationFn: ({ id, version }: { id: string; version: string }) =>
      apiRequest(`${adminPath}/${id}?version=${encodeURIComponent(version)}`, { method: 'DELETE' }),
    onSuccess: invalidate,
  });
}
