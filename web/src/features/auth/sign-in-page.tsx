import { useRef, useState } from 'react';

import { Button } from '@/components/ui/button';
import { FormField, inputClass } from '@/features/settings/form-field';
import { ApiError } from '@/lib/api-client';

import { useSignIn } from './api';
import { AuthScreen } from './auth-screen';

/**
 * The sign-in form for local accounts. It replaces the app at the current address, so after
 * sign-in the page that was asked for simply appears. Every failure shows the same message.
 */
export function SignInPage() {
  const signIn = useSignIn();
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [missing, setMissing] = useState<{ username?: boolean; password?: boolean }>({});
  const usernameInput = useRef<HTMLInputElement>(null);

  const failure =
    signIn.error === null
      ? null
      : signIn.error instanceof ApiError && signIn.error.status === 429
        ? 'Too many sign-in attempts. Wait a minute and try again.'
        : signIn.error instanceof ApiError && signIn.error.status === 401
          ? signIn.error.message
          : 'Sign-in is not available right now. Try again shortly.';

  return (
    <AuthScreen title="Sign in to AdoPulse" summary="Use the account your administrator created for you.">
      <form
        noValidate
        className="flex flex-col gap-5"
        onSubmit={(event) => {
          event.preventDefault();
          const empty = { username: username.trim() === '', password: password === '' };
          setMissing(empty);
          if (empty.username || empty.password) {
            usernameInput.current?.focus();
            return;
          }
          signIn.mutate(
            { username: username.trim(), password },
            {
              onError: () => {
                setPassword('');
              },
            },
          );
        }}
      >
        {failure === null ? null : (
          <p role="alert" className="rounded-lg border border-failure/50 px-4 py-3 text-sm">
            {failure}
          </p>
        )}
        <FormField label="Username" errors={missing.username ? ['Enter your username.'] : undefined}>
          {(props) => (
            <input
              {...props}
              ref={usernameInput}
              className={inputClass}
              autoComplete="username"
              autoCapitalize="none"
              spellCheck={false}
              value={username}
              onChange={(event) => {
                setUsername(event.target.value);
              }}
            />
          )}
        </FormField>
        <FormField label="Password" errors={missing.password ? ['Enter your password.'] : undefined}>
          {(props) => (
            <input
              {...props}
              type="password"
              className={inputClass}
              autoComplete="current-password"
              value={password}
              onChange={(event) => {
                setPassword(event.target.value);
              }}
            />
          )}
        </FormField>
        <Button type="submit" disabled={signIn.isPending}>
          {signIn.isPending ? 'Signing in…' : 'Sign in'}
        </Button>
      </form>
    </AuthScreen>
  );
}
