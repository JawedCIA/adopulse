import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import { problem, profile, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

async function seriousViolations(): Promise<string[]> {
  const results = await axe.run(document.body, {
    resultTypes: ['violations'],
    rules: { 'color-contrast': { enabled: false } },
  });
  return results.violations
    .filter((violation) => violation.impact === 'serious' || violation.impact === 'critical')
    .map((violation) => violation.id);
}

describe('settings page', () => {
  it('shows a loading state', () => {
    server.use(
      http.get('*/api/admin/connections', async () => {
        await delay('infinite');
        return HttpResponse.json([]);
      }),
    );

    renderApp('/settings');

    expect(screen.getByRole('heading', { level: 1, name: 'Settings' })).toBeInTheDocument();
    expect(screen.getByLabelText('Loading connections')).toHaveAttribute('aria-busy', 'true');
  });

  it('shows an empty state with a way to add the first connection', async () => {
    renderApp('/settings');

    expect(await screen.findByText('No connections yet')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Add connection' })).toBeEnabled();
  });

  it('shows an error state with a retry that recovers', async () => {
    let fail = true;
    server.use(
      http.get('*/api/admin/connections', () =>
        fail ? problem(500, 'Server error') : HttpResponse.json([profile()]),
      ),
    );
    const { user } = renderApp('/settings');

    expect(await screen.findByRole('alert')).toHaveTextContent('Connections could not be loaded');
    fail = false;
    await user.click(screen.getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('heading', { level: 2, name: 'Local mock' })).toBeInTheDocument();
  });

  it('lists connections without ever showing a secret', async () => {
    server.use(
      http.get('*/api/admin/connections', () =>
        HttpResponse.json([
          profile(),
          profile({
            id: '33333333-3333-4333-8333-333333333333',
            name: 'Prod',
            baseUrl: 'https://ado.example.local',
            authMode: 'Integrated',
            hasSecret: false,
          }),
        ]),
      ),
    );

    renderApp('/settings');

    const heading = await screen.findByRole('heading', { level: 2, name: 'Local mock' });
    const card = heading.closest('article');
    if (card === null) {
      throw new Error('The connection card is not an article.');
    }
    expect(within(card).getByText('http://localhost:5080')).toBeInTheDocument();
    expect(within(card).getByText('Token saved')).toBeInTheDocument();
    expect(screen.getByRole('heading', { level: 2, name: 'Prod' })).toBeInTheDocument();
    expect(await seriousViolations()).toEqual([]);
  });

  it('tells non-Admins they cannot manage connections', async () => {
    server.use(http.get('*/api/me', () => HttpResponse.json(viewerUser)));

    renderApp('/settings');

    expect(await screen.findByText('Only administrators can manage connections.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Add connection' })).not.toBeInTheDocument();
  });

  it('adds a connection and shows field errors from the API inline', async () => {
    const bodies: unknown[] = [];
    let attempt = 0;
    server.use(
      http.post('*/api/admin/connections', async ({ request }) => {
        bodies.push(await request.json());
        attempt++;
        return attempt === 1
          ? problem(400, 'One or more validation errors occurred.', { baseUrl: ['Use https.'] })
          : HttpResponse.json(profile(), { status: 201 });
      }),
    );
    const { user } = renderApp('/settings');
    await user.click(await screen.findByRole('button', { name: 'Add connection' }));

    await user.type(screen.getByLabelText('Name'), 'Local mock');
    await user.type(screen.getByLabelText('Base URL'), 'http://ado.example.local');
    await user.type(screen.getByLabelText('Collections'), 'DefaultCollection, Second');
    await user.type(screen.getByLabelText('Personal access token'), 'example-pat');
    await user.click(screen.getByRole('button', { name: 'Save connection' }));

    const baseUrl = screen.getByLabelText('Base URL');
    expect(await screen.findByText('Use https.')).toBeInTheDocument();
    expect(baseUrl).toHaveAttribute('aria-invalid', 'true');
    expect(bodies[0]).toMatchObject({
      name: 'Local mock',
      collections: ['DefaultCollection', 'Second'],
      authMode: 'Pat',
      secret: 'example-pat',
    });

    await user.clear(baseUrl);
    await user.type(baseUrl, 'http://localhost:5080');
    await user.click(screen.getByRole('button', { name: 'Save connection' }));

    await waitFor(() => {
      expect(screen.queryByRole('button', { name: 'Save connection' })).not.toBeInTheDocument();
    });
  });

  it('keeps the saved token when the token field is left blank on edit', async () => {
    let body: Record<string, unknown> = {};
    server.use(
      http.get('*/api/admin/connections', () => HttpResponse.json([profile()])),
      http.put('*/api/admin/connections/:id', async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(profile());
      }),
    );
    const { user } = renderApp('/settings');

    await user.click(await screen.findByRole('button', { name: 'Edit Local mock' }));
    expect(screen.getByLabelText('Personal access token')).toHaveAttribute(
      'placeholder',
      'Leave blank to keep the saved token',
    );
    await user.click(screen.getByRole('button', { name: 'Save connection' }));

    await waitFor(() => {
      expect(body).toMatchObject({ name: 'Local mock', version: profile().version });
    });
    expect(body).not.toHaveProperty('secret');
  });

  it('explains a conflict when someone else changed the connection', async () => {
    server.use(
      http.get('*/api/admin/connections', () => HttpResponse.json([profile()])),
      http.put('*/api/admin/connections/:id', () => problem(409, 'Changed by someone else')),
    );
    const { user } = renderApp('/settings');

    await user.click(await screen.findByRole('button', { name: 'Edit Local mock' }));
    await user.click(screen.getByRole('button', { name: 'Save connection' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('changed by someone else');
  });

  it('asks for confirmation before deleting, then deletes with the loaded version', async () => {
    let deleted = '';
    server.use(
      http.get('*/api/admin/connections', () => HttpResponse.json(deleted ? [] : [profile()])),
      http.delete('*/api/admin/connections/:id', ({ request }) => {
        deleted = request.url;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { user } = renderApp('/settings');

    await user.click(await screen.findByRole('button', { name: 'Delete Local mock' }));
    const confirm = screen.getByRole('alertdialog', { name: 'Delete Local mock?' });
    expect(deleted).toBe('');
    await user.click(within(confirm).getByRole('button', { name: 'Delete' }));

    await waitFor(() => {
      expect(deleted).toContain(`version=${profile().version}`);
    });
    expect(await screen.findByText('No connections yet')).toBeInTheDocument();
  });

  it('opens the edit form in place of the connection, with focus in it', async () => {
    const second = profile({ id: '33333333-3333-4333-8333-333333333333', name: 'Second mock' });
    server.use(http.get('*/api/admin/connections', () => HttpResponse.json([profile(), second])));
    const { user } = renderApp('/settings');

    await user.click(await screen.findByRole('button', { name: 'Edit Second mock' }));
    const form = screen.getByRole('form', { name: 'Edit Second mock' });
    const firstCard = screen.getByRole('heading', { level: 2, name: 'Local mock' });

    expect(screen.queryByRole('button', { name: 'Edit Second mock' })).not.toBeInTheDocument();
    expect(firstCard.compareDocumentPosition(form) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(within(form).getByLabelText('Name')).toHaveFocus();
  });

  it('shows the delete confirmation next to the connection, with focus on Cancel', async () => {
    const second = profile({ id: '33333333-3333-4333-8333-333333333333', name: 'Second mock' });
    server.use(http.get('*/api/admin/connections', () => HttpResponse.json([profile(), second])));
    const { user } = renderApp('/settings');

    await user.click(await screen.findByRole('button', { name: 'Delete Second mock' }));
    const confirm = screen.getByRole('alertdialog', { name: 'Delete Second mock?' });
    const deleteButton = screen.getByRole('button', { name: 'Delete Second mock' });
    const firstCard = screen.getByRole('heading', { level: 2, name: 'Local mock' });

    expect(firstCard.compareDocumentPosition(confirm) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(deleteButton.compareDocumentPosition(confirm) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(within(confirm).getByRole('button', { name: 'Cancel' })).toHaveFocus();
  });

  it('puts focus in the add form when it opens', async () => {
    const { user } = renderApp('/settings');

    await user.click(await screen.findByRole('button', { name: 'Add connection' }));

    expect(within(screen.getByRole('form', { name: 'Add connection' })).getByLabelText('Name')).toHaveFocus();
  });

  it('keeps the form accessible', async () => {
    const { user } = renderApp('/settings');

    await user.click(await screen.findByRole('button', { name: 'Add connection' }));

    expect(await seriousViolations()).toEqual([]);
  });
});
