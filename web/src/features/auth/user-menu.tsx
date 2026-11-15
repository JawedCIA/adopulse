import { LogOut, UserRound } from 'lucide-react';

import { Button } from '@/components/ui/button';

import { useSignOut } from './api';
import { useCurrentUser } from './current-user';

/**
 * Who is signed in, in the header. Local accounts also get Sign out; Windows sign-in has no
 * sign-out of its own. Shows nothing until the user is known.
 */
export function UserMenu() {
  const user = useCurrentUser();
  const signOut = useSignOut();

  if (user.data === undefined) {
    return null;
  }

  return (
    <div className="flex items-center gap-2">
      <span className="hidden items-center gap-2 text-sm text-muted-foreground sm:flex">
        <UserRound aria-hidden="true" className="size-4" />
        {user.data.name}
      </span>
      {user.data.canSignOut ? (
        <Button
          variant="ghost"
          size="sm"
          disabled={signOut.isPending}
          onClick={() => {
            signOut.mutate();
          }}
        >
          <LogOut aria-hidden="true" />
          Sign out
        </Button>
      ) : null}
      {signOut.isError ? (
        <p role="alert" className="text-sm text-failure">
          Sign-out failed. Try again.
        </p>
      ) : null}
    </div>
  );
}
