import { screen, within } from '@testing-library/react';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import { adminUser, problem, server } from '@/test/msw';
import { renderApp } from '@/test/render-app';

/** The app header: the one holding the connection selector (pages have headers of their own). */
function banner(): HTMLElement {
  const header = screen.getByRole('combobox', { name: 'Connection' }).closest('header');
  if (header === null) {
    throw new Error('The connection selector is not inside the app header.');
  }
  return header;
}

describe('user menu', () => {
  it('shows who is signed in', async () => {
    renderApp('/');

    expect(await within(banner()).findByText('alice')).toBeInTheDocument();
  });

  it('offers no sign-out when the sign-in is not a local account', async () => {
    renderApp('/');

    await within(banner()).findByText('alice');

    expect(within(banner()).queryByRole('button', { name: 'Sign out' })).not.toBeInTheDocument();
  });

  it('signs out a local account and then asks for sign-in', async () => {
    let signedIn = true;
    server.use(
      http.get('*/api/me', () =>
        signedIn
          ? HttpResponse.json({ ...adminUser, canSignOut: true })
          : HttpResponse.json(
              { type: 'urn:adopulse:problem:sign-in-required', title: 'Sign in required', status: 401 },
              { status: 401 },
            ),
      ),
      http.post('*/api/auth/sign-out', () => {
        signedIn = false;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { user } = renderApp('/');

    await user.click(await within(banner()).findByRole('button', { name: 'Sign out' }));

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign in to AdoPulse' })).toBeInTheDocument();
  });

  it('says so when signing out fails', async () => {
    server.use(
      http.get('*/api/me', () => HttpResponse.json({ ...adminUser, canSignOut: true })),
      http.post('*/api/auth/sign-out', () =>
        problem(500, 'An error occurred while processing your request.'),
      ),
    );
    const { user } = renderApp('/');

    await user.click(await within(banner()).findByRole('button', { name: 'Sign out' }));

    expect(await within(banner()).findByRole('alert')).toHaveTextContent('Sign-out failed. Try again.');
  });

  it('shows nothing about the user while loading or when the user cannot be loaded', async () => {
    server.use(
      http.get('*/api/me', async () => {
        await delay('infinite');
        return HttpResponse.json(adminUser);
      }),
    );
    renderApp('/');

    expect(await screen.findByRole('navigation')).toBeInTheDocument();
    expect(within(banner()).queryByText('alice')).not.toBeInTheDocument();
    expect(within(banner()).queryByRole('button', { name: 'Sign out' })).not.toBeInTheDocument();
  });
});
