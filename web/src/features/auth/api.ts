import { useMutation, useQueryClient } from '@tanstack/react-query';

import { apiRequest } from '@/lib/api-client';

export type SignInInput = { username: string; password: string };

export type PasswordChangeInput = { currentPassword: string; newPassword: string };

/**
 * Sign-in, sign-out, and the user's own password change (LocalAccounts mode). Each success refetches
 * everything, so the app shows exactly what the new session may see.
 */
export function useSignIn() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (input: SignInInput) => apiRequest('/api/auth/sign-in', { method: 'POST', body: input }),
    onSuccess: () => queryClient.resetQueries(),
  });
}

export function useSignOut() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () => apiRequest('/api/auth/sign-out', { method: 'POST' }),
    onSuccess: () => queryClient.resetQueries(),
  });
}

export function useChangePassword() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (input: PasswordChangeInput) =>
      apiRequest('/api/me/password', { method: 'POST', body: input }),
    onSuccess: () => queryClient.resetQueries(),
  });
}
