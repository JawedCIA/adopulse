import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import type { CollectionFreshness } from '@/features/ops/api';
import { minutesAgo, problem, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

import type { ProjectWorkItems, WorkItemsResponse } from './api';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';

function fresh(
  collectorState: CollectionFreshness['collectorState'] = 'ok',
  asOf: string | null = minutesAgo(0),
): CollectionFreshness {
  return { collection: 'DefaultCollection', asOf, collectorState };
}

const platform: ProjectWorkItems = {
  collection: 'DefaultCollection',
  project: 'Platform',
  total: 12,
  complete: true,
  source: 'analytics',
  categories: [
    { category: 'Proposed', count: 3 },
    { category: 'InProgress', count: 4 },
    { category: 'Completed', count: 5 },
  ],
  types: [
    {
      type: 'Bug',
      total: 8,
      categories: [
        { category: 'Proposed', count: 3 },
        { category: 'Completed', count: 5 },
      ],
      states: [
        { state: 'New', category: 'Proposed', count: 3 },
        { state: 'Closed', category: 'Completed', count: 5 },
      ],
    },
    {
      type: 'User Story',
      total: 4,
      categories: [{ category: 'InProgress', count: 4 }],
      states: [{ state: 'Active', category: 'InProgress', count: 4 }],
    },
  ],
};

const support: ProjectWorkItems = {
  collection: 'DefaultCollection',
  project: 'Support',
  total: 3,
  complete: true,
  source: 'wiql',
  categories: [
    { category: 'InProgress', count: 2 },
    { category: 'OnHold', count: 1 },
  ],
  types: [
    {
      type: 'Bug',
      total: 3,
      categories: [
        { category: 'InProgress', count: 2 },
        { category: 'OnHold', count: 1 },
      ],
      states: [
        { state: 'Committed', category: 'InProgress', count: 2 },
        { state: 'Parked', category: 'OnHold', count: 1 },
      ],
    },
  ],
};

function response(overrides: Partial<WorkItemsResponse> = {}): WorkItemsResponse {
  return {
    connectionId,
    freshness: [fresh()],
    projectNames: ['Platform', 'Support'],
    total: 15,
    complete: true,
    scanned: 0,
    source: 'mixed',
    categories: [
      { category: 'Proposed', count: 3 },
      { category: 'InProgress', count: 6 },
      { category: 'Completed', count: 5 },
      { category: 'OnHold', count: 1 },
    ],
    projects: [platform, support],
    ...overrides,
  };
}

/** One connection with the given counts; returns the URLs requested. */
function workItems(body: WorkItemsResponse | ((url: URL) => WorkItemsResponse) = response()) {
  const requests: URL[] = [];
  server.use(
    http.get('*/api/connections', () => HttpResponse.json([{ id: connectionId, name: 'Prod ADO' }])),
    http.get('*/api/insights/work-items', ({ request }) => {
      const url = new URL(request.url);
      requests.push(url);
      return HttpResponse.json(typeof body === 'function' ? body(url) : body);
    }),
  );
  return requests;
}

function tile(label: string) {
  return within(screen.getByRole('region', { name: 'By category' })).getByRole('group', { name: label });
}

describe('work items page', () => {
  it('asks Admins to add a connection when there is none', async () => {
    renderApp('/work-items');

    expect(await screen.findByText('No Azure DevOps connection yet')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Add a connection in Settings' })).toHaveAttribute(
      'href',
      '/settings',
    );
  });

  it('tells other users to ask an administrator for a connection', async () => {
    server.use(http.get('*/api/me', () => HttpResponse.json(viewerUser)));
    renderApp('/work-items');

    expect(
      await screen.findByText('Ask an administrator to add a connection to Azure DevOps.'),
    ).toBeInTheDocument();
  });

  it('shows a loading state while the counts load', async () => {
    workItems();
    server.use(
      http.get('*/api/insights/work-items', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    renderApp('/work-items');

    expect(await screen.findByRole('status', { name: 'Loading work items' })).toBeInTheDocument();
  });

  it('offers a retry when the counts fail to load', async () => {
    let calls = 0;
    workItems();
    server.use(
      http.get('*/api/insights/work-items', () => {
        calls += 1;
        return calls === 1 ? problem(500, 'Server error') : HttpResponse.json(response());
      }),
    );
    const { user } = renderApp('/work-items');

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Work item counts could not be loaded.');
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('region', { name: 'By category' })).toBeInTheDocument();
  });

  it('says when the work items have not been collected yet', async () => {
    workItems(response({ freshness: [fresh('never', null)], projects: [], total: 0, categories: [] }));
    renderApp('/work-items');

    expect(await within(screen.getByRole('main')).findByText('Not collected yet')).toBeInTheDocument();
  });

  it('says when a first count is still running and shows the partial numbers', async () => {
    workItems(response({ complete: false, scanned: 42_000 }));
    renderApp('/work-items');

    expect(await screen.findByText(/Counting work items… 42,000 read so far\./)).toBeInTheDocument();
    expect(
      screen.getByText(/The totals are partial until the first full count finishes\./),
    ).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'By category' })).toBeInTheDocument();
  });

  it('says when there are no work items', async () => {
    workItems(response({ total: 0, categories: [], projects: [] }));
    renderApp('/work-items');

    expect(await screen.findByText('No work items')).toBeInTheDocument();
  });

  it('shows a tile per category: the five known ones, then any other the server sent', async () => {
    workItems();
    renderApp('/work-items');

    await screen.findByRole('region', { name: 'By category' });
    expect(tile('All')).toHaveTextContent('15');
    expect(tile('Proposed')).toHaveTextContent('3');
    expect(tile('In progress')).toHaveTextContent('6');
    expect(tile('Resolved')).toHaveTextContent('0');
    expect(tile('Completed')).toHaveTextContent('5');
    expect(tile('Removed')).toHaveTextContent('0');
    expect(tile('OnHold')).toHaveTextContent('1');
  });

  it('draws the types chart with a label that says what it shows', async () => {
    workItems();
    renderApp('/work-items');

    expect(
      await screen.findByRole('img', {
        name: 'Work items by type and state category for all projects: 15 work items across 2 types',
      }),
    ).toBeInTheDocument();
  });

  it('shows the same numbers as a table, merging each type across projects, with its states on request', async () => {
    workItems();
    const { user } = renderApp('/work-items');

    await user.click(await screen.findByRole('button', { name: 'Show as table' }));

    const table = screen.getByRole('table', { name: 'Work items by type and state category' });
    expect(
      within(table)
        .getAllByRole('columnheader')
        .map((header) => header.textContent),
    ).toEqual(['Type', 'Total', 'Proposed', 'In progress', 'Completed', 'OnHold']);
    const bug = within(table).getByRole('row', { name: /^Bug/ });
    expect(
      within(bug)
        .getAllByRole('cell')
        .map((cell) => cell.textContent),
    ).toEqual(['11', '3', '2', '5', '1']);

    await user.click(within(table).getByRole('button', { name: 'Bug' }));

    const states = within(table).getByRole('list', { name: 'States of Bug' });
    expect(
      within(states)
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual(['New(Proposed)3', 'Committed(In progress)2', 'Closed(Completed)5', 'Parked(OnHold)1']);
    expect(within(table).getByRole('button', { name: 'Bug' })).toHaveAttribute('aria-expanded', 'true');
  });

  it('sorts its types by a column, kept in the address (F-080)', async () => {
    workItems();
    const { user, router } = renderApp('/work-items');

    await user.click(await screen.findByRole('button', { name: 'Show as table' }));
    const table = screen.getByRole('table', { name: 'Work items by type and state category' });
    const types = () =>
      within(table)
        .getAllByRole('rowheader')
        .map((header) => header.textContent);
    expect(types()).toEqual(['Bug', 'User Story']);

    await user.click(within(table).getByRole('button', { name: 'Total' }));

    expect(types()).toEqual(['User Story', 'Bug']);
    expect(router.state.location.search).toContain('sort.types=total%3Aasc');
  });

  it('filters by project and keeps the choice in the address', async () => {
    const requests = workItems((url) =>
      url.searchParams.get('project') === 'Support'
        ? response({ total: 3, projects: [support], categories: support.categories })
        : response(),
    );
    const { user, router } = renderApp('/work-items');

    await screen.findByRole('region', { name: 'By category' });
    await user.selectOptions(screen.getByLabelText('Project'), 'Support');

    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get('project')).toBe('Support');
    });
    expect(router.state.location.search).toBe('?project=Support');
    await waitFor(() => {
      expect(tile('All')).toHaveTextContent('3');
    });
    expect(screen.getByRole('img', { name: /for Support:/ })).toBeInTheDocument();
  });

  it('says the counts came from Analytics', async () => {
    workItems(response({ source: 'analytics', projects: [platform] }));
    renderApp('/work-items');

    expect(await screen.findByText('Counted by Analytics')).toBeInTheDocument();
  });

  it('says the counts came from the work item scan', async () => {
    workItems(response({ source: 'wiql', projects: [support] }));
    renderApp('/work-items');

    expect(await screen.findByText('Counted by work item scan')).toBeInTheDocument();
  });

  it('says which projects each source counted when they differ', async () => {
    workItems();
    renderApp('/work-items');

    const source = await screen.findByRole('note', { name: 'Where the counts came from' });
    expect(source).toHaveTextContent('Counted by Analytics: Platform. Counted by work item scan: Support.');
  });

  it('shows no source when there are no projects', async () => {
    workItems(response({ source: null, total: 0, categories: [], projects: [] }));
    renderApp('/work-items');

    await screen.findByText('No work items');
    expect(screen.queryByRole('note', { name: 'Where the counts came from' })).not.toBeInTheDocument();
  });

  it('warns when the data is stale and still shows it', async () => {
    workItems(response({ freshness: [fresh('late', minutesAgo(40))] }));
    renderApp('/work-items');

    expect(await screen.findByText('Data as of 40 min ago. Collection is late.')).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'By category' })).toBeInTheDocument();
  });

  it('has no serious accessibility violations with data', async () => {
    workItems(response({ complete: false, scanned: 10 }));
    renderApp('/work-items');
    await screen.findByRole('img', { name: /^Work items by type/ });

    const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
    expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
  });
});
