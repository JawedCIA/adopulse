import { useState } from 'react';

import { Button } from '@/components/ui/button';
import { FormField, inputClass } from '@/features/settings/form-field';
import { ApiError } from '@/lib/api-client';

import { useChangePassword, useSignOut } from './api';
import { AuthScreen } from './auth-screen';

/**
 * Shown instead of the app while a local account must change the password an Admin set.
 * The API's password rules come back as errors under the fields.
 */
export function ChangePasswordPage() {
  const change = useChangePassword();
  const signOut = useSignOut();
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [repeat, setRepeat] = useState('');
  const [mismatch, setMismatch] = useState(false);

  const error = change.error instanceof ApiError ? change.error : undefined;
  const fieldErrors = error?.fieldErrors ?? {};
  const banner =
    change.error === null || Object.keys(fieldErrors).length > 0
      ? null
      : (error?.message ?? 'The password could not be changed.');

  return (
    <AuthScreen
      title="Choose a new password"
      summary="Your administrator set a temporary password. Choose your own to continue."
    >
      <form
        noValidate
        className="flex flex-col gap-5"
        onSubmit={(event) => {
          event.preventDefault();
          const differs = next !== repeat;
          setMismatch(differs);
          if (!differs) {
            change.mutate({ currentPassword: current, newPassword: next });
          }
        }}
      >
        {banner === null ? null : (
          <p role="alert" className="rounded-lg border border-failure/50 px-4 py-3 text-sm">
            {banner}
          </p>
        )}
        <FormField label="Current password" errors={fieldErrors.currentPassword}>
          {(props) => (
            <input
              {...props}
              type="password"
              className={inputClass}
              autoComplete="current-password"
              value={current}
              onChange={(event) => {
                setCurrent(event.target.value);
              }}
            />
          )}
        </FormField>
        <FormField
          label="New password"
          hint="At least 12 characters, without your username."
          errors={fieldErrors.newPassword}
        >
          {(props) => (
            <input
              {...props}
              type="password"
              className={inputClass}
              autoComplete="new-password"
              value={next}
              onChange={(event) => {
                setNext(event.target.value);
              }}
            />
          )}
        </FormField>
        <FormField
          label="Repeat the new password"
          errors={mismatch ? ['The new passwords do not match.'] : undefined}
        >
          {(props) => (
            <input
              {...props}
              type="password"
              className={inputClass}
              autoComplete="new-password"
              value={repeat}
              onChange={(event) => {
                setRepeat(event.target.value);
              }}
            />
          )}
        </FormField>
        <div className="flex flex-wrap items-center gap-3">
          <Button type="submit" disabled={change.isPending}>
            {change.isPending ? 'Saving…' : 'Change password'}
          </Button>
          <Button
            type="button"
            variant="ghost"
            disabled={signOut.isPending}
            onClick={() => {
              signOut.mutate();
            }}
          >
            Sign out
          </Button>
        </div>
      </form>
    </AuthScreen>
  );
}
