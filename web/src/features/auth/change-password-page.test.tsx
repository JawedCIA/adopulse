import { screen } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import { adminUser, problem, server } from '@/test/msw';
import { renderApp } from '@/test/render-app';

/** /api/me reports must-change until the change succeeds. */
function mustChange() {
  let changed = false;
  const bodies: unknown[] = [];
  server.use(
    http.get('*/api/me', () =>
      HttpResponse.json({ ...adminUser, canSignOut: true, mustChangePassword: !changed }),
    ),
    http.post('*/api/me/password', async ({ request }) => {
      bodies.push(await request.json());
      changed = true;
      return new HttpResponse(null, { status: 204 });
    }),
  );
  return bodies;
}

async function fill(
  user: ReturnType<typeof renderApp>['user'],
  current: string,
  next: string,
  repeat = next,
) {
  await user.type(await screen.findByLabelText('Current password'), current);
  await user.type(screen.getByLabelText('New password'), next);
  await user.type(screen.getByLabelText('Repeat the new password'), repeat);
  await user.click(screen.getByRole('button', { name: 'Change password' }));
}

describe('change password page', () => {
  it('asks for a new password before anything else, then shows the page that was asked for', async () => {
    const bodies = mustChange();
    const { user } = renderApp('/queue');

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Choose a new password' }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('navigation')).not.toBeInTheDocument();
    await fill(user, 'the temporary one', 'a brand new passphrase');

    expect(await screen.findByRole('heading', { level: 1, name: 'Queue' })).toBeInTheDocument();
    expect(bodies).toEqual([{ currentPassword: 'the temporary one', newPassword: 'a brand new passphrase' }]);
  });

  it('checks that the new passwords match before sending', async () => {
    const bodies = mustChange();
    const { user } = renderApp('/');

    await fill(user, 'the temporary one', 'a brand new passphrase', 'a different passphrase');

    expect(screen.getByText('The new passwords do not match.')).toBeInTheDocument();
    expect(bodies).toEqual([]);
  });

  it('shows the API field errors under the fields', async () => {
    server.use(
      http.get('*/api/me', () =>
        HttpResponse.json({ ...adminUser, canSignOut: true, mustChangePassword: true }),
      ),
      http.post('*/api/me/password', () =>
        problem(400, 'One or more validation errors occurred.', {
          currentPassword: ['That is not your current password.'],
          newPassword: ['Use at least 12 characters.'],
        }),
      ),
    );
    const { user } = renderApp('/');

    await fill(user, 'wrong', 'short');

    expect(await screen.findByText('That is not your current password.')).toBeInTheDocument();
    expect(screen.getByText('Use at least 12 characters.')).toBeInTheDocument();
    expect(screen.getByLabelText('Current password')).toHaveAccessibleDescription(
      'That is not your current password.',
    );
  });

  it('shows an error when the change fails for another reason', async () => {
    server.use(
      http.get('*/api/me', () =>
        HttpResponse.json({ ...adminUser, canSignOut: true, mustChangePassword: true }),
      ),
      http.post('*/api/me/password', () => problem(500, 'An error occurred while processing your request.')),
    );
    const { user } = renderApp('/');

    await fill(user, 'the temporary one', 'a brand new passphrase');

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'An error occurred while processing your request.',
    );
  });

  it('disables the form while saving', async () => {
    server.use(
      http.get('*/api/me', () =>
        HttpResponse.json({ ...adminUser, canSignOut: true, mustChangePassword: true }),
      ),
      http.post('*/api/me/password', async () => {
        await delay('infinite');
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { user } = renderApp('/');

    await fill(user, 'the temporary one', 'a brand new passphrase');

    expect(await screen.findByRole('button', { name: 'Saving…' })).toBeDisabled();
  });

  it('offers to sign out instead', async () => {
    mustChange();
    let signedOut = false;
    server.use(
      http.post('*/api/auth/sign-out', () => {
        signedOut = true;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { user } = renderApp('/');

    await user.click(await screen.findByRole('button', { name: 'Sign out' }));

    expect(signedOut).toBe(true);
  });

  it('is accessible', async () => {
    mustChange();
    renderApp('/');
    await screen.findByRole('heading', { level: 1, name: 'Choose a new password' });

    const results = await axe.run(document.body, {
      resultTypes: ['violations'],
      rules: { 'color-contrast': { enabled: false } },
    });

    expect(
      results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical').map((v) => v.id),
    ).toEqual([]);
  });
});
