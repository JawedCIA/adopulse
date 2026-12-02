import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import type { CollectorJobStatus } from '@/features/collector/api';
import { collectorStatus, problem, profile, server, testResult, viewerUser } from '@/test/msw';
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

  it('adds a connection that signs in with a Windows username and password', async () => {
    const bodies: unknown[] = [];
    server.use(
      http.post('*/api/admin/connections', async ({ request }) => {
        bodies.push(await request.json());
        return HttpResponse.json(profile(), { status: 201 });
      }),
    );
    const { user } = renderApp('/settings');
    await user.click(await screen.findByRole('button', { name: 'Add connection' }));

    await user.type(screen.getByLabelText('Name'), 'Prod ADO');
    await user.type(screen.getByLabelText('Base URL'), 'https://ado.example.local/tfs');
    await user.type(screen.getByLabelText('Collections'), 'DefaultCollection');
    await user.click(screen.getByRole('radio', { name: 'Use a Windows username and password' }));
    expect(screen.queryByLabelText('Personal access token')).not.toBeInTheDocument();
    await user.type(screen.getByLabelText('Windows account'), 'CONTOSO\\svc-adopulse');
    await user.type(screen.getByLabelText('Password'), 'example-domain-password');
    await user.click(screen.getByRole('button', { name: 'Save connection' }));

    await waitFor(() => {
      expect(bodies[0]).toMatchObject({
        authMode: 'WindowsCredentials',
        username: 'CONTOSO\\svc-adopulse',
        secret: 'example-domain-password',
      });
    });
  });

  it('shows the Windows account on the connection, never the password', async () => {
    server.use(
      http.get('*/api/admin/connections', () =>
        HttpResponse.json([profile({ authMode: 'WindowsCredentials', username: 'CONTOSO\\svc-adopulse' })]),
      ),
    );

    renderApp('/settings');

    expect(await screen.findByText('Windows account CONTOSO\\svc-adopulse')).toBeInTheDocument();
    expect(screen.getByText('Password saved')).toBeInTheDocument();
  });

  it('asks for a new secret when the sign-in method changes', async () => {
    server.use(http.get('*/api/admin/connections', () => HttpResponse.json([profile()])));
    const { user } = renderApp('/settings');

    await user.click(await screen.findByRole('button', { name: 'Edit Local mock' }));
    await user.click(screen.getByRole('radio', { name: 'Use a Windows username and password' }));

    expect(screen.getByLabelText('Password')).not.toHaveAttribute(
      'placeholder',
      'Leave blank to keep the saved password',
    );
    expect(screen.queryByRole('checkbox', { name: 'Remove the saved password' })).not.toBeInTheDocument();
  });

  it('tests a connection and lists what it can read', async () => {
    let tested = false;
    server.use(
      http.get('*/api/admin/connections', () =>
        HttpResponse.json([
          tested
            ? profile({
                probedAt: '2026-11-15T09:00:00Z',
                probeSummary: 'Connected. 1 of 2 areas available.',
                probeAreas: [
                  { area: 'core', status: 'available' },
                  { area: 'distributedTask', status: 'notPermitted' },
                ],
              })
            : profile(),
        ]),
      ),
      http.post('*/api/admin/connections/:id/test', () => {
        tested = true;
        return HttpResponse.json(testResult({ summary: 'Connected. 1 of 2 areas available.' }));
      }),
    );
    const { user } = renderApp('/settings');

    await user.click(await screen.findByRole('button', { name: 'Test connection to Local mock' }));

    const card = screen.getByRole('article');
    expect(await within(card).findByText('Connected. 1 of 2 areas available.')).toBeInTheDocument();
    expect(within(card).getByText('Projects')).toBeInTheDocument();
    expect(within(card).getByText('Available')).toBeInTheDocument();
    expect(within(card).getByText('Agents and pools')).toBeInTheDocument();
    expect(within(card).getByText('Not permitted')).toBeInTheDocument();
    expect(within(card).getByText(/Last tested/)).toBeInTheDocument();
  });

  it('says why a test failed', async () => {
    server.use(
      http.get('*/api/admin/connections', () => HttpResponse.json([profile()])),
      http.post('*/api/admin/connections/:id/test', () =>
        HttpResponse.json(
          testResult({
            succeeded: false,
            summary: 'Sign-in to Azure DevOps failed. Check the account and its token or password.',
            areas: [],
          }),
        ),
      ),
    );
    const { user } = renderApp('/settings');

    await user.click(await screen.findByRole('button', { name: 'Test connection to Local mock' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Sign-in to Azure DevOps failed. Check the account and its token or password.',
    );
  });

  it('shows an error when the test cannot run', async () => {
    server.use(
      http.get('*/api/admin/connections', () => HttpResponse.json([profile()])),
      http.post('*/api/admin/connections/:id/test', () => problem(429, 'Too many requests')),
    );
    const { user } = renderApp('/settings');

    await user.click(await screen.findByRole('button', { name: 'Test connection to Local mock' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('The test could not run: Too many requests');
  });

  it('disables the test button while testing', async () => {
    server.use(
      http.get('*/api/admin/connections', () => HttpResponse.json([profile()])),
      http.post('*/api/admin/connections/:id/test', async () => {
        await delay('infinite');
        return HttpResponse.json(testResult());
      }),
    );
    const { user } = renderApp('/settings');

    await user.click(await screen.findByRole('button', { name: 'Test connection to Local mock' }));

    expect(await screen.findByRole('button', { name: 'Testing connection to Local mock' })).toBeDisabled();
  });

  it('says a connection has not been tested yet', async () => {
    server.use(http.get('*/api/admin/connections', () => HttpResponse.json([profile()])));

    renderApp('/settings');

    expect(await screen.findByText('Not tested yet.')).toBeInTheDocument();
  });

  it('tests a connection right after it is saved', async () => {
    let testedId = '';
    server.use(
      http.get('*/api/admin/connections', () => HttpResponse.json([profile()])),
      http.put('*/api/admin/connections/:id', () => HttpResponse.json(profile())),
      http.post('*/api/admin/connections/:id/test', ({ params }) => {
        testedId = String(params.id);
        return HttpResponse.json(testResult());
      }),
    );
    const { user } = renderApp('/settings');

    await user.click(await screen.findByRole('button', { name: 'Edit Local mock' }));
    await user.click(screen.getByRole('button', { name: 'Save connection' }));

    await waitFor(() => {
      expect(testedId).toBe(profile().id);
    });
  });

  it.each<[Partial<CollectorJobStatus>, string]>([
    [{ state: 'ok', lagSeconds: 12, itemCount: 18 }, 'Agents: collected 12 s ago (18 agents)'],
    [{ state: 'late', lagSeconds: 150, itemCount: 18 }, 'Agents: late, last collected 2 min ago'],
    [
      { state: 'failing', lastError: 'Azure DevOps refused the credentials (401).' },
      'Agents: failing: Azure DevOps refused the credentials (401).',
    ],
    [
      { state: 'skipped', lastError: 'Agents and pools are not permitted.' },
      'Agents: skipped: Agents and pools are not permitted.',
    ],
    [{ state: 'never' }, 'Agents: not collected yet'],
    [{ job: 'queue', state: 'ok', lagSeconds: 5, itemCount: 3 }, 'Queue: collected 5 s ago (3 records)'],
  ])('shows the collection status %o', async (overrides, text) => {
    server.use(
      http.get('*/api/admin/connections', () => HttpResponse.json([profile()])),
      http.get('*/api/collector/status', () => HttpResponse.json([collectorStatus(overrides)])),
    );

    renderApp('/settings');

    expect(await screen.findByText(text)).toBeInTheDocument();
  });

  it('shows a server-wide job as all collections, first, on a connection with several (F-081)', async () => {
    server.use(
      http.get('*/api/admin/connections', () =>
        HttpResponse.json([profile({ collections: ['DefaultCollection', 'Archive'] })]),
      ),
      http.get('*/api/collector/status', () =>
        HttpResponse.json([
          collectorStatus({ job: 'builds', collection: 'DefaultCollection' }),
          collectorStatus({ job: 'builds', collection: 'Archive' }),
          collectorStatus({ job: 'agents', state: 'ok', lagSeconds: 12, itemCount: 18 }),
        ]),
      ),
    );

    renderApp('/settings');

    const list = await screen.findByRole('list', { name: 'Collection for Local mock' });
    expect(
      within(list)
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual([
      'Agents in all collections: collected 12 s ago (18 agents)',
      'builds in DefaultCollection: not collected yet',
      'builds in Archive: not collected yet',
    ]);
  });

  it('says so while the collection status loads, and when it cannot load', async () => {
    let fail = false;
    server.use(
      http.get('*/api/admin/connections', () => HttpResponse.json([profile()])),
      http.get('*/api/collector/status', async () => {
        if (fail) {
          return problem(500, 'An error occurred while processing your request.');
        }
        await delay('infinite');
        return HttpResponse.json([]);
      }),
    );
    const view = renderApp('/settings');

    expect(await screen.findByText('Checking collection…')).toBeInTheDocument();

    fail = true;
    view.unmount();
    renderApp('/settings');
    expect(await screen.findByText('Collection status is unavailable.')).toBeInTheDocument();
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
