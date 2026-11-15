import { screen } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import { adminUser, server } from '@/test/msw';
import { renderApp } from '@/test/render-app';

const signInRequired = () =>
  HttpResponse.json(
    { type: 'urn:adopulse:problem:sign-in-required', title: 'Sign in required', status: 401 },
    { status: 401, headers: { 'Content-Type': 'application/problem+json' } },
  );

const incorrect = () =>
  HttpResponse.json(
    {
      type: 'about:blank',
      title: 'Sign-in failed',
      detail: 'Username or password is incorrect.',
      status: 401,
    },
    { status: 401, headers: { 'Content-Type': 'application/problem+json' } },
  );

/** /api/me answers 401 until a sign-in succeeds. */
function signedOut() {
  let signedIn = false;
  const bodies: unknown[] = [];
  server.use(
    http.get('*/api/me', () =>
      signedIn ? HttpResponse.json({ ...adminUser, canSignOut: true }) : signInRequired(),
    ),
    http.post('*/api/auth/sign-in', async ({ request }) => {
      bodies.push(await request.json());
      signedIn = true;
      return new HttpResponse(null, { status: 204 });
    }),
  );
  return bodies;
}

async function fillAndSubmit(user: ReturnType<typeof renderApp>['user'], username: string, password: string) {
  await user.type(await screen.findByLabelText('Username'), username);
  await user.type(screen.getByLabelText('Password'), password);
  await user.click(screen.getByRole('button', { name: 'Sign in' }));
}

describe('sign-in page', () => {
  it('asks for sign-in instead of the app, then shows the page that was asked for', async () => {
    const bodies = signedOut();
    const { user } = renderApp('/agents');

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign in to AdoPulse' })).toBeInTheDocument();
    expect(screen.queryByRole('navigation')).not.toBeInTheDocument();
    await fillAndSubmit(user, 'alice', 'correct horse battery staple');

    expect(await screen.findByRole('heading', { level: 1, name: 'Agents' })).toBeInTheDocument();
    expect(bodies).toEqual([{ username: 'alice', password: 'correct horse battery staple' }]);
  });

  it('shows the one failure message and keeps the username', async () => {
    server.use(http.get('*/api/me', signInRequired), http.post('*/api/auth/sign-in', incorrect));
    const { user } = renderApp('/');

    await fillAndSubmit(user, 'alice', 'not the password');

    expect(await screen.findByRole('alert')).toHaveTextContent('Username or password is incorrect.');
    expect(screen.getByLabelText('Username')).toHaveValue('alice');
    expect(screen.getByLabelText('Password')).toHaveValue('');
  });

  it('explains when there were too many attempts', async () => {
    server.use(
      http.get('*/api/me', signInRequired),
      http.post('*/api/auth/sign-in', () =>
        HttpResponse.json(
          { title: 'Too many requests', status: 429 },
          { status: 429, headers: { 'Retry-After': '60' } },
        ),
      ),
    );
    const { user } = renderApp('/');

    await fillAndSubmit(user, 'alice', 'whatever it is');

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Too many sign-in attempts. Wait a minute and try again.',
    );
  });

  it('disables the form while signing in', async () => {
    server.use(
      http.get('*/api/me', signInRequired),
      http.post('*/api/auth/sign-in', async () => {
        await delay('infinite');
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { user } = renderApp('/');

    await fillAndSubmit(user, 'alice', 'whatever it is');

    expect(await screen.findByRole('button', { name: 'Signing in…' })).toBeDisabled();
  });

  it('asks for both fields before sending anything', async () => {
    const bodies = signedOut();
    const { user } = renderApp('/');

    await user.click(await screen.findByRole('button', { name: 'Sign in' }));

    expect(screen.getByText('Enter your username.')).toBeInTheDocument();
    expect(screen.getByText('Enter your password.')).toBeInTheDocument();
    expect(screen.getByLabelText('Username')).toHaveFocus();
    expect(bodies).toEqual([]);
  });

  it('does not mistake a Windows sign-in failure for a form sign-in', async () => {
    server.use(
      http.get('*/api/me', () =>
        HttpResponse.json({ type: 'about:blank', title: 'Unauthorized', status: 401 }, { status: 401 }),
      ),
    );

    renderApp('/');

    expect(await screen.findByRole('navigation')).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Sign in to AdoPulse' })).not.toBeInTheDocument();
  });

  it('is accessible', async () => {
    signedOut();
    renderApp('/');
    await screen.findByRole('heading', { level: 1, name: 'Sign in to AdoPulse' });

    const results = await axe.run(document.body, {
      resultTypes: ['violations'],
      rules: { 'color-contrast': { enabled: false } },
    });

    expect(
      results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical').map((v) => v.id),
    ).toEqual([]);
  });
});
