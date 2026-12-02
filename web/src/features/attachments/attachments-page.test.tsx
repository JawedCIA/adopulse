import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import type { CollectionFreshness } from '@/features/ops/api';
import { minutesAgo, problem, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

import type { AttachmentsResponse } from './api';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';

function fresh(
  collectorState: CollectionFreshness['collectorState'] = 'ok',
  asOf: string | null = minutesAgo(0),
): CollectionFreshness {
  return { collection: 'DefaultCollection', asOf, collectorState };
}

function response(overrides: Partial<AttachmentsResponse> = {}): AttachmentsResponse {
  return {
    connectionId,
    freshness: [fresh()],
    window: '7d',
    summary: {
      attachments: 6,
      bytes: 3 * 1024 * 1024,
      workItems: 4,
      testCases: 2,
      mismatches: 1,
      unchecked: 1,
    },
    types: [
      { type: 'Test Case', isTestCase: true, attachments: 2, bytes: 2048 },
      { type: 'Bug', isTestCase: false, attachments: 4, bytes: 3 * 1024 * 1024 - 2048 },
    ],
    days: [
      { date: '2026-11-19', attachments: 0, bytes: 0 },
      { date: '2026-11-20', attachments: 6, bytes: 3 * 1024 * 1024 },
    ],
    recent: [
      {
        collection: 'DefaultCollection',
        project: 'Platform',
        workItemId: 42,
        type: 'Test Case',
        isTestCase: true,
        title: 'Checkout works',
        attachments: 3,
        bytes: 2048,
        mismatches: 1,
        lastAttached: minutesAgo(30),
        files: [
          {
            name: '<b>shot</b>.png',
            realType: 'windowsExecutable',
            realTypeName: 'Windows executable',
            mismatch: 'Named .png, but the content is a Windows executable.',
          },
          { name: 'results.trx', realType: 'text', realTypeName: 'text', mismatch: null },
          { name: 'later.log', realType: null, realTypeName: null, mismatch: null },
        ],
        url: 'https://ado.example.local/tfs/DefaultCollection/Platform/_workitems/edit/42',
      },
    ],
    projects: ['Payments', 'Platform'],
    ...overrides,
  };
}

function attachments(body: AttachmentsResponse | ((url: URL) => AttachmentsResponse) = response()) {
  const requests: URL[] = [];
  server.use(
    http.get('*/api/connections', () => HttpResponse.json([{ id: connectionId, name: 'Prod ADO' }])),
    http.get('*/api/insights/attachments', ({ request }) => {
      const url = new URL(request.url);
      requests.push(url);
      return HttpResponse.json(typeof body === 'function' ? body(url) : body);
    }),
  );
  return requests;
}

function tile(label: string) {
  return within(screen.getByRole('region', { name: 'Summary' })).getByRole('group', { name: label });
}

const empty = { attachments: 0, bytes: 0, workItems: 0, testCases: 0, mismatches: 0, unchecked: 0 };

describe('attachments page', () => {
  it('asks Admins to add a connection when there is none', async () => {
    renderApp('/attachments');

    expect(await screen.findByText('No Azure DevOps connection yet')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Add a connection in Settings' })).toHaveAttribute(
      'href',
      '/settings',
    );
  });

  it('tells other users to ask an administrator for a connection', async () => {
    server.use(http.get('*/api/me', () => HttpResponse.json(viewerUser)));
    renderApp('/attachments');

    expect(
      await screen.findByText('Ask an administrator to add a connection to Azure DevOps.'),
    ).toBeInTheDocument();
  });

  it('shows a loading state while the attachments load', async () => {
    attachments();
    server.use(
      http.get('*/api/insights/attachments', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    renderApp('/attachments');

    expect(await screen.findByRole('status', { name: 'Loading attachments' })).toBeInTheDocument();
  });

  it('offers a retry when the attachments fail to load', async () => {
    let calls = 0;
    attachments();
    server.use(
      http.get('*/api/insights/attachments', () => {
        calls += 1;
        return calls === 1 ? problem(500, 'Server error') : HttpResponse.json(response());
      }),
    );
    const { user } = renderApp('/attachments');

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Attachments could not be loaded.');
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('region', { name: 'Summary' })).toBeInTheDocument();
  });

  it('says when the attachments have not been collected yet', async () => {
    attachments(response({ freshness: [fresh('never', null)] }));
    renderApp('/attachments');

    expect(await within(screen.getByRole('main')).findByText('Not collected yet')).toBeInTheDocument();
  });

  it('says when nothing was attached in the window', async () => {
    attachments(response({ summary: { ...empty }, types: [], recent: [] }));
    renderApp('/attachments?testCases=true');

    expect(await screen.findByText('Nothing attached')).toBeInTheDocument();
    expect(screen.getByText('No files were attached to test cases in the last 7 days.')).toBeInTheDocument();
  });

  it('says so when no file name hides its content', async () => {
    attachments(response({ summary: { ...empty }, types: [], recent: [] }));
    renderApp('/attachments?mismatches=true');

    expect(await screen.findByText('No mismatches')).toBeInTheDocument();
    expect(
      screen.getByText('No file attached in the last 7 days has a name that hides what it is.'),
    ).toBeInTheDocument();
    expect(screen.getByLabelText('Mismatches only')).toBeChecked();
  });

  it('summarizes files, size, and test cases', async () => {
    attachments();
    renderApp('/attachments');

    await screen.findByRole('region', { name: 'Summary' });
    expect(tile('Files attached')).toHaveTextContent('6on 4 work items');
    expect(tile('Total size')).toHaveTextContent('3 MB');
    expect(tile('Test cases')).toHaveTextContent('2with new attachments');
    expect(tile("Name doesn't match content")).toHaveTextContent('1to look at · 1 not checked yet');
    expect(tile("Name doesn't match content").querySelector('.motion-safe\\:animate-pulse')).not.toBeNull();
  });

  it('shows a calm tile when every checked name fits', async () => {
    attachments(response({ summary: { ...response().summary, mismatches: 0, unchecked: 0 } }));
    renderApp('/attachments');

    await screen.findByRole('region', { name: 'Summary' });
    expect(tile("Name doesn't match content")).toHaveTextContent('0every checked name fits');
    expect(tile("Name doesn't match content").querySelector('.motion-safe\\:animate-pulse')).toBeNull();
  });

  it('draws files per day with a label, and as a table on request', async () => {
    attachments();
    const { user } = renderApp('/attachments');

    expect(
      await screen.findByRole('img', { name: 'Files attached per day in the last 7 days: 6 files, 3 MB' }),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Show as table' }));

    expect(
      within(screen.getByRole('table', { name: 'Files attached per day' }))
        .getAllByRole('row')
        .slice(1)
        .map((row) => row.textContent),
    ).toEqual(['2026-11-1900 B', '2026-11-2063 MB']);
  });

  it('lists types with test cases marked, and recent work items with file names as text and safe links', async () => {
    attachments();
    renderApp('/attachments');

    const types = await screen.findByRole('table', { name: 'Files attached by work item type' });
    expect(
      within(types)
        .getAllByRole('row')
        .slice(1)
        .map((row) => row.textContent),
    ).toEqual(['Test Case (test case)22 KB', 'Bug43 MB']);
    const recent = screen.getByRole('table', {
      name: 'Work items with recently attached files',
    });
    const cells = within(recent)
      .getAllByRole('cell')
      .map((cell) => cell.textContent);
    expect(cells).toEqual([
      'Test Case 42: Checkout works(opens in Azure DevOps)Platform',
      "<b>shot</b>.pngWindows executableName doesn't match content: Named .png, but the content is a Windows executable.results.trxtextlater.lognot checked yet",
      '3 · 2 KB',
      '30 min ago',
    ]);
    const link = within(recent).getByRole('link', { name: /Test Case 42/ });
    expect(link).toHaveAttribute(
      'href',
      'https://ado.example.local/tfs/DefaultCollection/Platform/_workitems/edit/42',
    );
    expect(link).toHaveAttribute('target', '_blank');
    expect(link).toHaveAttribute('rel', 'noopener noreferrer');
    expect(document.querySelector('b')).toBeNull();
  });

  it('sorts its days by a column, kept in the address (F-080)', async () => {
    attachments(
      response({
        days: [
          { date: '2026-11-20', attachments: 6, bytes: 3 * 1024 * 1024 },
          { date: '2026-11-19', attachments: 0, bytes: 0 },
        ],
      }),
    );
    const { user, router } = renderApp('/attachments');

    await user.click(await screen.findByRole('button', { name: 'Show as table' }));
    const table = screen.getByRole('table', { name: 'Files attached per day' });
    const days = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getByRole('rowheader').textContent);
    expect(days()).toEqual(['2026-11-20', '2026-11-19']);

    await user.click(within(table).getByRole('button', { name: 'Day' }));

    expect(days()).toEqual(['2026-11-19', '2026-11-20']);
    expect(router.state.location.search).toContain('sort.days=date%3Aasc');
  });

  it('sorts its types by a column, kept in the address (F-080)', async () => {
    attachments();
    const { user, router } = renderApp('/attachments');

    const table = await screen.findByRole('table', { name: 'Files attached by work item type' });
    const types = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getByRole('rowheader').textContent);
    expect(types()).toEqual(['Test Case (test case)', 'Bug']);

    await user.click(within(table).getByRole('button', { name: 'Type' }));

    expect(types()).toEqual(['Bug', 'Test Case (test case)']);
    expect(router.state.location.search).toContain('sort.types=type%3Aasc');
  });

  it('sorts its recently attached work items by a column, kept in the address (F-080)', async () => {
    const base = response();
    const first = base.recent[0];
    if (first === undefined) {
      throw new Error('The fixture has a recent work item.');
    }
    attachments(
      response({
        recent: [first, { ...first, workItemId: 7, title: 'Login works', attachments: 1, files: [] }],
      }),
    );
    const { user, router } = renderApp('/attachments');

    const table = await screen.findByRole('table', {
      name: 'Work items with recently attached files',
    });
    const ids = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getAllByRole('link')[0]?.textContent);
    expect(ids()).toEqual([
      'Test Case 42: Checkout works(opens in Azure DevOps)',
      'Test Case 7: Login works(opens in Azure DevOps)',
    ]);

    await user.click(within(table).getByRole('button', { name: 'Files' }));

    expect(ids()).toEqual([
      'Test Case 7: Login works(opens in Azure DevOps)',
      'Test Case 42: Checkout works(opens in Azure DevOps)',
    ]);
    expect(router.state.location.search).toContain('sort.recent=count%3Aasc');
  });

  it('keeps the window, project, and test-cases-only switch in the address', async () => {
    const requests = attachments();
    const { user, router } = renderApp('/attachments');

    await screen.findByRole('region', { name: 'Summary' });
    expect(requests.at(-1)?.searchParams.get('window')).toBe('7d');
    await user.click(screen.getByRole('button', { name: 'Last 30 days' }));
    await user.selectOptions(screen.getByLabelText('Project'), 'Platform');
    await user.click(screen.getByLabelText('Test cases only'));
    await user.click(screen.getByLabelText('Mismatches only'));

    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get('mismatches')).toBe('true');
    });
    expect(requests.at(-1)?.searchParams.get('testCases')).toBe('true');
    expect(requests.at(-1)?.searchParams.get('project')).toBe('Platform');
    expect(router.state.location.search).toBe('?window=30d&project=Platform&testCases=true&mismatches=true');
  });

  it('ignores values in the address that the endpoint would refuse', async () => {
    const requests = attachments();
    renderApp('/attachments?window=24h&testCases=false&mismatches=yes');

    await screen.findByRole('region', { name: 'Summary' });
    expect(requests.at(-1)?.searchParams.get('window')).toBe('7d');
    expect(requests.at(-1)?.searchParams.has('testCases')).toBe(false);
    expect(requests.at(-1)?.searchParams.has('mismatches')).toBe(false);
    expect(screen.getByLabelText('Test cases only')).not.toBeChecked();
    expect(screen.getByLabelText('Mismatches only')).not.toBeChecked();
  });

  it('warns when the data is stale and still shows it', async () => {
    attachments(response({ freshness: [fresh('late', minutesAgo(40))] }));
    renderApp('/attachments');

    expect(await screen.findByText('Data as of 40 min ago. Collection is late.')).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'Summary' })).toBeInTheDocument();
  });

  it('has no serious accessibility violations with data', async () => {
    attachments();
    renderApp('/attachments');
    await screen.findByRole('table', { name: 'Work items with recently attached files' });

    const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
    expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
  });
});
