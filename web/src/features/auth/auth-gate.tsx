import type { ReactNode } from 'react';

import { ChangePasswordPage } from './change-password-page';
import { isSignInRequired, useCurrentUser } from './current-user';
import { SignInPage } from './sign-in-page';

/**
 * Shows the sign-in form or the forced password change instead of the app when the API asks for
 * them (LocalAccounts mode), at the same address, so the page that was asked for appears after.
 * Anything else, including loading and other errors, renders the app, which has its own states.
 */
export function AuthGate({ children }: { children: ReactNode }) {
  const user = useCurrentUser();

  if (isSignInRequired(user.error)) {
    return <SignInPage />;
  }
  if (user.data?.mustChangePassword === true) {
    return <ChangePasswordPage />;
  }
  return children;
}
