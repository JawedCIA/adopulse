import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import type { CollectionFreshness } from '@/features/ops/api';
import { minutesAgo, problem, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

import type { UsagePeople, UsageResponse } from './api';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';

function fresh(
  collectorState: CollectionFreshness['collectorState'] = 'ok',
  asOf: string | null = minutesAgo(0),
): CollectionFreshness {
  return { collection: 'DefaultCollection', asOf, collectorState };
}

function usage(overrides: Partial<UsageResponse> = {}): UsageResponse {
  return {
    connectionId,
    freshness: [fresh()],
    window: '7d',
    activeLast24Hours: 42,
    activeLast7Days: 118,
    activeLast30Days: 205,
    days: [
      { date: '2026-11-20', people: 0 },
      { date: '2026-11-21', people: 42 },
    ],
    kinds: [
      { kind: 'workItem', people: 96, actions: 1200 },
      { kind: 'build', people: 47, actions: 310 },
      { kind: 'pullRequest', people: 54, actions: 88 },
      { kind: 'push', people: 61, actions: 640 },
    ],
    busiestHour: { start: '2026-11-21T10:00:00Z', people: 31, actions: 140 },
    projects: ['Payments', 'Platform'],
    ...overrides,
  };
}

function people(overrides: Partial<UsagePeople> = {}): UsagePeople {
  return {
    connectionId,
    window: '7d',
    people: [
      {
        displayName: '<b>Priya</b> Shah',
        account: 'FABRIKAM\\priya',
        actions: 27,
        byKind: { workItem: 23, build: 0, pullRequest: 4, push: 0 },
        lastActive: minutesAgo(10),
      },
    ],
    truncated: false,
    activityLogUrl: 'https://ado.example.local/tfs/_oi/',
    ...overrides,
  };
}

function serve(body: UsageResponse = usage(), names: UsagePeople = people()) {
  const requests: URL[] = [];
  const peopleRequests: URL[] = [];
  server.use(
    http.get('*/api/connections', () => HttpResponse.json([{ id: connectionId, name: 'Prod ADO' }])),
    http.get('*/api/usage', ({ request }) => {
      requests.push(new URL(request.url));
      return HttpResponse.json(body);
    }),
    http.get('*/api/admin/usage/people', ({ request }) => {
      peopleRequests.push(new URL(request.url));
      return HttpResponse.json(names);
    }),
  );
  return { requests, peopleRequests };
}

function asViewer() {
  server.use(http.get('*/api/me', () => HttpResponse.json(viewerUser)));
}

function tile(label: string) {
  return within(screen.getByRole('region', { name: 'Summary' })).getByRole('group', { name: label });
}

describe('usage page', () => {
  it('asks Admins to add a connection when there is none', async () => {
    renderApp('/usage');

    expect(await screen.findByText('No Azure DevOps connection yet')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Add a connection in Settings' })).toHaveAttribute(
      'href',
      '/settings',
    );
  });

  it('tells other users to ask an administrator for a connection', async () => {
    asViewer();
    renderApp('/usage');

    expect(
      await screen.findByText('Ask an administrator to add a connection to Azure DevOps.'),
    ).toBeInTheDocument();
  });

  it('shows a loading state while usage loads', async () => {
    serve();
    server.use(
      http.get('*/api/usage', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    renderApp('/usage');

    expect(await screen.findByRole('status', { name: 'Loading usage' })).toBeInTheDocument();
  });

  it('offers a retry when usage fails to load', async () => {
    let calls = 0;
    serve();
    server.use(
      http.get('*/api/usage', () => {
        calls += 1;
        return calls === 1 ? problem(500, 'Server error') : HttpResponse.json(usage());
      }),
    );
    const { user } = renderApp('/usage');

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Usage could not be loaded.');
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('region', { name: 'Summary' })).toBeInTheDocument();
  });

  it('says when usage has not been collected yet', async () => {
    serve(usage({ freshness: [fresh('never', null)] }));
    renderApp('/usage');

    expect(await within(screen.getByRole('main')).findByText('Not collected yet')).toBeInTheDocument();
  });

  it('says when nobody was active', async () => {
    serve(
      usage({
        activeLast24Hours: 0,
        activeLast7Days: 0,
        activeLast30Days: 0,
        days: [],
        kinds: [],
        busiestHour: null,
      }),
    );
    renderApp('/usage');

    expect(await screen.findByText('No activity')).toBeInTheDocument();
  });

  it('summarizes active people and the busiest hour, and says what is counted', async () => {
    serve();
    renderApp('/usage');

    await screen.findByRole('region', { name: 'Summary' });
    expect(tile('Last 24 hours')).toHaveTextContent('42people active');
    expect(tile('Last 7 days')).toHaveTextContent('118people active');
    expect(tile('Last 30 days')).toHaveTextContent('205people active');
    expect(tile('Busiest hour')).toHaveTextContent('31 people · 140 actions');
    expect(screen.getByText(/People who only browsed are not counted\./)).toBeInTheDocument();
  });

  it('draws people per day with a label, and as a table on request', async () => {
    serve();
    const { user } = renderApp('/usage');

    expect(
      await screen.findByRole('img', { name: 'Active people per day in the last 7 days' }),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Show as table' }));

    expect(
      within(screen.getByRole('table', { name: 'Active people per day' }))
        .getAllByRole('row')
        .slice(1)
        .map((row) => row.textContent),
    ).toEqual(['2026-11-200', '2026-11-2142']);
  });

  it('lists each kind of activity with its people and actions', async () => {
    serve();
    renderApp('/usage');

    const kinds = await screen.findByRole('table', { name: 'Active people by kind of activity' });
    expect(
      within(kinds)
        .getAllByRole('row')
        .slice(1)
        .map((row) => row.textContent),
    ).toEqual([
      'Changed work items961,200',
      'Requested builds47310',
      'Opened pull requests5488',
      'Pushed code61640',
    ]);
  });

  it('shows Admins the people, names as text, and the server activity log as a safe link', async () => {
    const { peopleRequests } = serve();
    renderApp('/usage');

    const table = await screen.findByRole('table', {
      name: 'People active in the last 7 days',
    });
    expect(
      within(table)
        .getAllByRole('cell')
        .map((cell) => cell.textContent),
    ).toEqual(['FABRIKAM\\priya', '23', '0', '4', '0', '27', '10 min ago']);
    expect(within(table).getByRole('rowheader')).toHaveTextContent('<b>Priya</b> Shah');
    expect(document.querySelector('b')).toBeNull();
    const link = screen.getByRole('link', { name: /Open the server's activity log/ });
    expect(link).toHaveAttribute('href', 'https://ado.example.local/tfs/_oi/');
    expect(link).toHaveAttribute('target', '_blank');
    expect(link).toHaveAttribute('rel', 'noopener noreferrer');
    expect(peopleRequests.at(-1)?.searchParams.get('window')).toBe('7d');
  });

  it('sorts its days by a column, kept in the address (F-080)', async () => {
    serve(
      usage({
        days: [
          { date: '2026-11-21', people: 42 },
          { date: '2026-11-20', people: 0 },
        ],
      }),
    );
    const { user, router } = renderApp('/usage');

    await user.click(await screen.findByRole('button', { name: 'Show as table' }));
    const table = screen.getByRole('table', { name: 'Active people per day' });
    const days = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getByRole('rowheader').textContent);
    expect(days()).toEqual(['2026-11-21', '2026-11-20']);

    await user.click(within(table).getByRole('button', { name: 'Day' }));

    expect(days()).toEqual(['2026-11-20', '2026-11-21']);
    expect(router.state.location.search).toContain('sort.usage-days=date%3Aasc');
  });

  it('sorts its kinds of activity by a column, kept in the address (F-080)', async () => {
    serve();
    const { user, router } = renderApp('/usage');

    const table = await screen.findByRole('table', { name: 'Active people by kind of activity' });
    const kinds = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getByRole('rowheader').textContent);
    expect(kinds()[0]).toBe('Changed work items');

    await user.click(within(table).getByRole('button', { name: 'Actions' }));

    expect(kinds()).toEqual([
      'Opened pull requests',
      'Requested builds',
      'Pushed code',
      'Changed work items',
    ]);
    expect(router.state.location.search).toContain('sort.usage-kinds=actions%3Aasc');
  });

  it('sorts its people by a column, kept in the address (F-080)', async () => {
    const base = people();
    const priya = base.people[0];
    if (priya === undefined) {
      throw new Error('The fixture has a person.');
    }
    serve(
      usage(),
      people({
        people: [
          priya,
          {
            displayName: 'Alex Kim',
            account: 'FABRIKAM\\alex',
            actions: 10,
            byKind: { workItem: 10, build: 0, pullRequest: 0, push: 0 },
            lastActive: minutesAgo(5),
          },
        ],
      }),
    );
    const { user, router } = renderApp('/usage');

    const table = await screen.findByRole('table', {
      name: 'People active in the last 7 days',
    });
    const names = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getByRole('rowheader').textContent);
    expect(names()).toEqual(['<b>Priya</b> Shah', 'Alex Kim']);

    await user.click(within(table).getByRole('button', { name: 'Total' }));

    expect(names()).toEqual(['Alex Kim', '<b>Priya</b> Shah']);
    expect(router.state.location.search).toContain('sort.usage-people=total%3Aasc');
  });

  it('says when the people list was cut', async () => {
    serve(usage(), people({ truncated: true }));
    renderApp('/usage');

    expect(await screen.findByText('Showing the 500 busiest people.')).toBeInTheDocument();
  });

  it('never asks for names for other users, and says names are for administrators', async () => {
    asViewer();
    const { peopleRequests } = serve();
    renderApp('/usage');

    await screen.findByRole('region', { name: 'Summary' });
    expect(screen.getByText('Names are shown to administrators only.')).toBeInTheDocument();
    expect(screen.queryByRole('table', { name: /People active/ })).toBeNull();
    expect(screen.queryByRole('link', { name: /activity log/ })).toBeNull();
    expect(peopleRequests).toHaveLength(0);
  });

  it('keeps the window and project in the address and ignores a window the endpoint would refuse', async () => {
    const { requests, peopleRequests } = serve();
    const { user, router } = renderApp('/usage?window=24h');

    await screen.findByRole('region', { name: 'Summary' });
    expect(requests.at(-1)?.searchParams.get('window')).toBe('7d');
    await user.click(screen.getByRole('button', { name: 'Last 30 days' }));
    await user.selectOptions(screen.getByLabelText('Project'), 'Platform');

    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get('project')).toBe('Platform');
    });
    expect(requests.at(-1)?.searchParams.get('window')).toBe('30d');
    expect(peopleRequests.at(-1)?.searchParams.get('project')).toBe('Platform');
    expect(router.state.location.search).toBe('?window=30d&project=Platform');
  });

  it('warns when the data is stale and still shows it', async () => {
    serve(usage({ freshness: [fresh('late', minutesAgo(40))] }));
    renderApp('/usage');

    expect(await screen.findByText('Data as of 40 min ago. Collection is late.')).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'Summary' })).toBeInTheDocument();
  });

  it('has no serious accessibility violations with data', async () => {
    serve();
    renderApp('/usage');
    await screen.findByRole('table', { name: 'People active in the last 7 days' });

    const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
    expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
  });
});
