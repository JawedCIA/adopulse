import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';

// Who has access (F-052): Admin only, read live from Azure DevOps when asked.

type Member = { name: string; account: string; kind: string; members: Member[] | null };

const memberSchema: z.ZodType<Member> = z.lazy(() =>
  z.object({
    name: z.string(),
    account: z.string(),
    kind: z.string(),
    members: z.array(memberSchema).nullable(),
  }),
);

export const accessProjectsSchema = z.object({
  connectionId: z.uuid(),
  collections: z.array(z.string()),
  collection: z.string(),
  projects: z.array(z.string()),
});

export const projectAccessSchema = z.object({
  connectionId: z.uuid(),
  collection: z.string(),
  project: z.string(),
  groups: z.array(
    z.object({
      name: z.string(),
      access: z.string(),
      custom: z.boolean(),
      members: z.array(memberSchema),
      people: z.number(),
      peopleCapped: z.boolean(),
    }),
  ),
  teams: z.array(
    z.object({
      name: z.string(),
      members: z.array(z.object({ name: z.string(), account: z.string(), isTeamAdmin: z.boolean() })),
    }),
  ),
  customGroupsListed: z.boolean(),
  readAt: z.string(),
});

export const personAccessSchema = z.object({
  connectionId: z.uuid(),
  collection: z.string(),
  // Identity ids are GUIDs from Azure DevOps, not always standard (RFC) UUIDs, so any GUID is accepted.
  matches: z.array(z.object({ id: z.guid(), name: z.string(), account: z.string(), kind: z.string() })),
  access: z
    .object({
      id: z.guid(),
      name: z.string(),
      account: z.string(),
      kind: z.string(),
      projects: z.array(
        z.object({ project: z.string(), group: z.string(), access: z.string(), path: z.array(z.string()) }),
      ),
      truncated: z.boolean(),
    })
    .nullable(),
  readAt: z.string(),
});

export type AccessMember = Member;
export type ProjectAccessResponse = z.infer<typeof projectAccessSchema>;
export type PersonAccessResponse = z.infer<typeof personAccessSchema>;

// Answers are kept by the server for 5 minutes; asking again within that is free, so no refetching here.
const settings = { staleTime: 5 * 60_000, refetchOnWindowFocus: false, retry: false } as const;

function query(connectionId: string | undefined, collection: string, values: Record<string, string>) {
  return new URLSearchParams({
    connectionId: connectionId ?? '',
    ...(collection === '' ? {} : { collection }),
    ...values,
  }).toString();
}

/** The connection's collections and the projects of one, for the pickers (GET /api/admin/access/projects). */
export function useAccessProjects(connectionId: string | undefined, collection: string) {
  return useQuery({
    queryKey: ['access', 'projects', connectionId, collection],
    queryFn: ({ signal }) =>
      apiRequest(`/api/admin/access/projects?${query(connectionId, collection, {})}`, {
        schema: accessProjectsSchema,
        signal,
      }),
    enabled: connectionId !== undefined,
    ...settings,
  });
}

/** A project's groups, members, and teams (GET /api/admin/access/project). */
export function useProjectAccess(connectionId: string | undefined, collection: string, project: string) {
  return useQuery({
    queryKey: ['access', 'project', connectionId, collection, project],
    queryFn: ({ signal }) =>
      apiRequest(`/api/admin/access/project?${query(connectionId, collection, { project })}`, {
        schema: projectAccessSchema,
        signal,
      }),
    enabled: connectionId !== undefined && project !== '',
    ...settings,
  });
}

/** People and AD groups matching a search, or one identity's access (GET /api/admin/access/person). */
export function usePersonAccess(
  connectionId: string | undefined,
  collection: string,
  question: { search: string } | { id: string } | null,
) {
  return useQuery({
    queryKey: ['access', 'person', connectionId, collection, question],
    queryFn: ({ signal }) =>
      apiRequest(`/api/admin/access/person?${query(connectionId, collection, question ?? {})}`, {
        schema: personAccessSchema,
        signal,
      }),
    enabled: connectionId !== undefined && question !== null,
    ...settings,
  });
}

/** What a kind of identity is, in words. */
export const kindLabel: Record<string, string> = {
  user: 'User',
  adGroup: 'AD group',
  azureDevOpsGroup: 'Azure DevOps group',
};
