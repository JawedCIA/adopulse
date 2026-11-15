import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';

const roleSchema = z.enum(['Viewer', 'Operator', 'Admin']);

export const currentUserSchema = z.object({
  name: z.string(),
  roles: z.array(roleSchema),
});

export type CurrentUser = z.infer<typeof currentUserSchema>;

export const currentUserQueryKey = ['me'] as const;

/** The signed-in user and their app roles (GET /api/me). */
export function useCurrentUser() {
  return useQuery({
    queryKey: currentUserQueryKey,
    queryFn: ({ signal }) => apiRequest('/api/me', { schema: currentUserSchema, signal }),
    staleTime: 5 * 60_000,
  });
}

export function isAdmin(user: CurrentUser | undefined): boolean {
  return user?.roles.includes('Admin') ?? false;
}
