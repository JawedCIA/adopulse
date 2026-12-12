import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';

import { ApiError, apiRequest } from '@/lib/api-client';

const roleSchema = z.enum(['Viewer', 'Operator', 'Admin']);

export const currentUserSchema = z.object({
  name: z.string(),
  roles: z.array(roleSchema),
  /** A local account that must change its password before using the app (F-027). */
  mustChangePassword: z.boolean(),
  /** True for local accounts, which sign in with a form and can sign out. */
  canSignOut: z.boolean(),
  /** The Docker demo, against the simulated Azure DevOps server (F-075): every page says so. */
  demo: z.boolean(),
});

export type CurrentUser = z.infer<typeof currentUserSchema>;

export const currentUserQueryKey = ['me'] as const;

/** The problem type the API sends when the user should sign in with the form (LocalAccounts mode). */
export const SIGN_IN_REQUIRED = 'urn:adopulse:problem:sign-in-required';

export function isSignInRequired(error: unknown): boolean {
  return error instanceof ApiError && error.status === 401 && error.problemType === SIGN_IN_REQUIRED;
}

/** The signed-in user and their app roles (GET /api/me). */
export function useCurrentUser() {
  return useQuery({
    queryKey: currentUserQueryKey,
    queryFn: ({ signal }) => apiRequest('/api/me', { schema: currentUserSchema, signal }),
    staleTime: 5 * 60_000,
    // Asking again will not sign anyone in: show the sign-in form at once.
    retry: (failures, error) => !(error instanceof ApiError && error.status === 401) && failures < 1,
  });
}

export function isAdmin(user: CurrentUser | undefined): boolean {
  return user?.roles.includes('Admin') ?? false;
}
