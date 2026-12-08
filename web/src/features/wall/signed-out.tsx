import { useQueryClient } from '@tanstack/react-query';
import { LogIn } from 'lucide-react';
import { useEffect } from 'react';

import { ApiError } from '@/lib/api-client';

import { wallType } from './wall-layout';

/** How often a signed-out wall asks again. */
export const retryEveryMs = 60_000;

/** Whether the server refused any of the wall's requests as not signed in (401). */
export function isSignedOut(errors: unknown[]): boolean {
  return errors.some((error) => error instanceof ApiError && error.status === 401);
}

/**
 * While signed out, asks for everything again every minute, so the wall comes back by itself once the browser is
 * signed in again (in another tab, or by Windows sign-in); it never signs itself out (F-086).
 */
export function useRetryWhileSignedOut(signedOut: boolean) {
  const queryClient = useQueryClient();
  useEffect(() => {
    if (!signedOut) {
      return;
    }
    const timer = window.setInterval(() => {
      void queryClient.invalidateQueries();
    }, retryEveryMs);
    return () => {
      window.clearInterval(timer);
    };
  }, [signedOut, queryClient]);
}

export function SignedOut() {
  return (
    <div
      role="alert"
      className="flex flex-1 flex-col items-center justify-center gap-[calc(2*var(--wu))] text-center"
    >
      <LogIn aria-hidden="true" className="size-[calc(8*var(--wu))] text-warning" />
      <p className="font-bold" style={{ fontSize: wallType.headline }}>
        Signed out: sign in again
      </p>
      <p className="text-muted-foreground" style={{ fontSize: wallType.label }}>
        The wall tries again every minute and comes back by itself once this browser is signed in.
      </p>
      {/* A full page load, so the browser's Windows sign-in or the sign-in form gets its turn. */}
      <a
        href="/wall"
        className="rounded-md border border-control-border px-[calc(2*var(--wu))] py-[calc(1*var(--wu))] font-semibold hover:text-accent focus-visible:outline-2 focus-visible:outline-accent"
        style={{ fontSize: wallType.label }}
      >
        Sign in
      </a>
    </div>
  );
}
