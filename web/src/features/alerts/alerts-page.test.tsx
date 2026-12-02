import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import { minutesAgo, operatorUser, problem, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

import type { AlertRules, AlertSettings, AlertsResponse } from './api';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';

function alerts(overrides: Partial<AlertsResponse> = {}): AlertsResponse {
  return {
    connectionId,
    days: 7,
    open: 1,
    acknowledged: 1,
    droppedLastDay: 0,
    alerts: [
      {
        id: 1,
        condition: 'idleAgents',
        rule: 'No idle agent in a pool',
        subject: 'Linux',
        summary: 'Linux: 0 of 6 agents idle',
        state: 'open',
        openedAt: minutesAgo(30),
        resolvedAt: null,
        acknowledgedAt: null,
        acknowledgedBy: null,
        note: null,
      },
      {
        id: 2,
        condition: 'failedRuns',
        rule: 'Failed runs',
        subject: 'Pipeline runs',
        summary: '2 failed runs in the last hour',
        state: 'acknowledged',
        openedAt: minutesAgo(20),
        resolvedAt: null,
        acknowledgedAt: minutesAgo(10),
        acknowledgedBy: 'olga',
        note: 'Rerunning the flaky stage.',
      },
      {
        id: 3,
        condition: 'platform',
        rule: 'Azure DevOps down or degraded',
        subject: 'Azure DevOps',
        summary: 'Azure DevOps is down: The last 3 checks failed.',
        state: 'resolved',
        openedAt: minutesAgo(180),
        resolvedAt: minutesAgo(120),
        acknowledgedAt: null,
        acknowledgedBy: null,
        note: null,
      },
    ],
    ...overrides,
  };
}

const rules: AlertRules = {
  connectionId,
  version: '33333333-3333-4333-8333-333333333333',
  emailConfigured: false,
  webhookConfigured: true,
  rules: [
    {
      condition: 'idleAgents',
      rule: 'No idle agent in a pool',
      enabled: true,
      threshold: null,
      thresholdUnit: null,
      inApp: true,
      email: false,
      webhook: false,
      recipients: null,
    },
    {
      condition: 'waitP95',
      rule: 'Long queue wait',
      enabled: true,
      threshold: 5,
      thresholdUnit: 'minutes',
      inApp: true,
      email: false,
      webhook: false,
      recipients: null,
    },
  ],
};

const settings: AlertSettings = {
  version: '44444444-4444-4444-8444-444444444444',
  smtpHost: 'mail.example.local',
  smtpPort: 587,
  smtpTls: 'startTls',
  smtpFrom: 'adopulse@example.local',
  smtpUsername: 'adopulse',
  hasSmtpPassword: true,
  webhookUrl: null,
  hasWebhookSecret: false,
  trustedCaBundlePath: null,
};

function serve(body: AlertsResponse = alerts()) {
  const calls = {
    acknowledged: [] as unknown[],
    rules: [] as unknown[],
    settings: [] as unknown[],
    states: [] as (string | null)[],
  };
  server.use(
    http.get('*/api/connections', () => HttpResponse.json([{ id: connectionId, name: 'Prod ADO' }])),
    http.get('*/api/alerts', ({ request }) => {
      const state = new URL(request.url).searchParams.get('state');
      calls.states.push(state);
      return HttpResponse.json(
        state === null ? body : { ...body, alerts: body.alerts.filter((alert) => alert.state === state) },
      );
    }),
    http.post('*/api/alerts/:id/acknowledge', async ({ request, params }) => {
      calls.acknowledged.push({ id: params.id, ...((await request.json()) as object) });
      return HttpResponse.json({
        ...body.alerts[0],
        state: 'acknowledged',
        acknowledgedAt: minutesAgo(0),
        acknowledgedBy: 'olga',
      });
    }),
    http.get('*/api/admin/alerts/rules', () => HttpResponse.json(rules)),
    http.put('*/api/admin/alerts/rules', async ({ request }) => {
      calls.rules.push(await request.json());
      return HttpResponse.json(rules);
    }),
    http.get('*/api/admin/alerts/settings', () => HttpResponse.json(settings)),
    http.put('*/api/admin/alerts/settings', async ({ request }) => {
      calls.settings.push(await request.json());
      return HttpResponse.json(settings);
    }),
    http.post('*/api/admin/alerts/test-email', () =>
      HttpResponse.json({
        succeeded: false,
        message:
          'The mail server mail.example.local does not offer STARTTLS; AdoPulse never sends mail in plain text.',
      }),
    ),
    http.post('*/api/admin/alerts/test-webhook', () =>
      HttpResponse.json({
        succeeded: false,
        message: 'The webhook is not set up: enter an https URL first.',
      }),
    ),
  );
  return calls;
}

describe('alerts page', () => {
  it('asks Admins to add a connection when there is none', async () => {
    renderApp('/alerts');

    expect(await screen.findByText('No Azure DevOps connection yet')).toBeInTheDocument();
  });

  it('shows a loading state while the alerts load', async () => {
    serve();
    server.use(
      http.get('*/api/alerts', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    renderApp('/alerts');

    expect(await screen.findAllByRole('status', { name: 'Loading alerts' })).not.toHaveLength(0);
  });

  it('offers a retry when the alerts fail to load', async () => {
    let calls = 0;
    serve();
    server.use(
      http.get('*/api/alerts', ({ request }) => {
        // The header bell asks for open alerts only; the page's own first request fails.
        if (new URL(request.url).searchParams.get('state') === 'open') {
          return HttpResponse.json(alerts());
        }
        calls += 1;
        return calls === 1 ? problem(500, 'Server error') : HttpResponse.json(alerts());
      }),
    );
    const { user } = renderApp('/alerts');

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Alerts could not be loaded.');
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('list', { name: 'Alerts' })).toBeInTheDocument();
  });

  it('says all is quiet when there are no alerts', async () => {
    serve(alerts({ open: 0, acknowledged: 0, alerts: [] }));
    renderApp('/alerts');

    expect(await screen.findByText('No alerts in the last 7 days. All quiet.')).toBeInTheDocument();
  });

  it('lists open, acknowledged, and resolved alerts with their rule, what was measured, and their times', async () => {
    serve();
    renderApp('/alerts');

    const list = await screen.findByRole('list', { name: 'Alerts' });
    const items = within(list).getAllByRole('listitem');
    expect(items[0]).toHaveTextContent(
      'Linux· No idle agent in a pool · OpenLinux: 0 of 6 agents idleOpened 30 min ago',
    );
    expect(items[1]).toHaveTextContent('acknowledged by olga 10 min ago');
    expect(items[1]).toHaveTextContent('Note: Rerunning the flaky stage.');
    expect(items[2]).toHaveTextContent('Resolved');
    expect(screen.getByText('1 open · 1 acknowledged')).toBeInTheDocument();
  });

  it('filters by state and keeps it in the address', async () => {
    const calls = serve();
    const { user } = renderApp('/alerts');

    await screen.findByRole('list', { name: 'Alerts' });
    await user.click(screen.getByRole('button', { name: 'Resolved' }));

    await waitFor(() => {
      expect(calls.states).toContain('resolved');
    });
    expect(screen.getByRole('button', { name: 'Resolved' })).toHaveAttribute('aria-pressed', 'true');
    expect(within(screen.getByRole('list', { name: 'Alerts' })).getAllByRole('listitem')).toHaveLength(1);
  });

  it('lets Operators acknowledge an open alert with a note', async () => {
    const calls = serve();
    server.use(http.get('*/api/me', () => HttpResponse.json(operatorUser)));
    const { user } = renderApp('/alerts');

    await user.click(
      await screen.findByRole('button', { name: 'Acknowledge Linux: No idle agent in a pool' }),
    );
    await user.type(screen.getByLabelText('Note (optional)'), 'Adding an agent.');
    await user.click(screen.getByRole('button', { name: 'Acknowledge' }));

    await waitFor(() => {
      expect(calls.acknowledged).toEqual([{ id: '1', note: 'Adding an agent.' }]);
    });
    expect(screen.queryByRole('region', { name: 'Alert rules' })).toBeNull();
  });

  it('says when an alert is no longer open as it is acknowledged', async () => {
    serve();
    server.use(http.post('*/api/alerts/:id/acknowledge', () => problem(409, 'Already resolved')));
    const { user } = renderApp('/alerts');

    await user.click(
      await screen.findByRole('button', { name: 'Acknowledge Linux: No idle agent in a pool' }),
    );
    await user.click(screen.getByRole('button', { name: 'Acknowledge' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('This alert is no longer open.');
  });

  it('shows Viewers the alerts without acknowledging or the Admin sections', async () => {
    serve();
    server.use(http.get('*/api/me', () => HttpResponse.json(viewerUser)));
    renderApp('/alerts');

    await screen.findByRole('list', { name: 'Alerts' });
    // "Acknowledge <subject>: <rule>", not the "Acknowledged" filter.
    expect(screen.queryByRole('button', { name: /^Acknowledge / })).toBeNull();
    expect(screen.queryByRole('region', { name: 'Alert rules' })).toBeNull();
    expect(screen.queryByRole('region', { name: 'Where alerts go' })).toBeNull();
  });

  it('counts notifications dropped by the hourly limit', async () => {
    serve(alerts({ droppedLastDay: 4 }));
    renderApp('/alerts');

    expect(
      await screen.findByText('4 notifications were dropped in the last day by the hourly limit.'),
    ).toBeInTheDocument();
  });

  it('lets Admins change a rule threshold and channels, and saves every rule with the version', async () => {
    const calls = serve();
    const { user } = renderApp('/alerts');

    const section = await screen.findByRole('region', { name: 'Alert rules' });
    expect(await within(section).findByText(/Email not set up yet/)).toBeInTheDocument();
    const threshold = await within(section).findByLabelText('Long queue wait: threshold in minutes');
    await user.clear(threshold);
    await user.type(threshold, '15');
    await user.click(within(section).getByLabelText('Long queue wait: webhook'));
    await user.click(within(section).getByRole('button', { name: 'Save' }));

    await waitFor(() => {
      expect(calls.rules).toEqual([
        {
          version: rules.version,
          rules: [
            {
              condition: 'idleAgents',
              enabled: true,
              threshold: null,
              inApp: true,
              email: false,
              webhook: false,
              recipients: null,
            },
            {
              condition: 'waitP95',
              enabled: true,
              threshold: 15,
              inApp: true,
              email: false,
              webhook: true,
              recipients: null,
            },
          ],
        },
      ]);
    });
    expect(await within(section).findByText('Saved.')).toBeInTheDocument();
  });

  it('sorts its alert rules by a column, kept in the address (F-080)', async () => {
    serve();
    const { user, router } = renderApp('/alerts');

    const table = await screen.findByRole('table', { name: 'Alert rules' });
    const names = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getByRole('rowheader').textContent);
    expect(names()).toEqual(['No idle agent in a pool', 'Long queue wait']);

    await user.click(within(table).getByRole('button', { name: 'Rule' }));

    expect(names()).toEqual(['Long queue wait', 'No idle agent in a pool']);
    expect(router.state.location.search).toContain('sort.alert-rules=rule%3Aasc');
  });

  it('shows why the rules could not be saved', async () => {
    serve();
    server.use(
      http.put('*/api/admin/alerts/rules', () =>
        problem(400, 'Validation', { rules: ['Long queue wait: email needs at least one recipient.'] }),
      ),
    );
    const { user } = renderApp('/alerts');

    const section = await screen.findByRole('region', { name: 'Alert rules' });
    await user.click(await within(section).findByRole('button', { name: 'Save' }));

    expect(await within(section).findByRole('alert')).toHaveTextContent(
      'Long queue wait: email needs at least one recipient.',
    );
  });

  it('keeps a saved password unless a new one is typed, and never shows it', async () => {
    const calls = serve();
    const { user } = renderApp('/alerts');

    const section = await screen.findByRole('region', { name: 'Where alerts go' });
    const password = await within(section).findByLabelText('Password');
    expect(password).toHaveValue('');
    expect(password).toHaveAttribute('placeholder', 'Saved; leave empty to keep');
    await user.type(
      within(section).getByLabelText('Webhook URL (https)'),
      'https://hooks.example.local/adopulse',
    );
    await user.click(within(section).getByRole('button', { name: 'Save' }));

    await waitFor(() => {
      expect(calls.settings).toEqual([
        {
          version: settings.version,
          smtpHost: 'mail.example.local',
          smtpPort: 587,
          smtpTls: 'startTls',
          smtpFrom: 'adopulse@example.local',
          smtpUsername: 'adopulse',
          smtpPassword: null,
          webhookUrl: 'https://hooks.example.local/adopulse',
          webhookSecret: null,
          trustedCaBundlePath: '',
        },
      ]);
    });
  });

  it('runs the test email and webhook and says what happened', async () => {
    serve();
    const { user } = renderApp('/alerts');

    const section = await screen.findByRole('region', { name: 'Where alerts go' });
    await user.type(await within(section).findByLabelText('Send a test email to'), 'ops@example.local');
    await user.click(within(section).getByRole('button', { name: 'Send test email' }));
    await user.click(within(section).getByRole('button', { name: 'Send test webhook' }));

    expect(await within(section).findByText(/does not offer STARTTLS/)).toBeInTheDocument();
    expect(
      await within(section).findByText('The webhook is not set up: enter an https URL first.'),
    ).toBeInTheDocument();
  });

  it('shows the open alerts on the header bell', async () => {
    serve(alerts({ open: 3 }));
    renderApp('/');

    expect(await screen.findByRole('link', { name: 'Alerts: 3 open' })).toHaveAttribute('href', '/alerts');
  });

  it('has no serious accessibility violations with data', async () => {
    serve();
    renderApp('/alerts');
    await screen.findByRole('region', { name: 'Where alerts go' });
    await screen.findByLabelText('Password');

    const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
    expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
  });
});
