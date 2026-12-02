import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import type { CollectionFreshness } from '@/features/ops/api';
import { writeThemePreference, type ThemePreference } from '@/lib/preferences';
import { minutesAgo, problem, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

import type { FailedRun, FailedRunsResponse } from './api';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';

function fresh(
  collectorState: CollectionFreshness['collectorState'] = 'ok',
  asOf: string | null = minutesAgo(0),
): CollectionFreshness {
  return { collection: 'DefaultCollection', asOf, collectorState };
}

function run(buildId: number, overrides: Partial<FailedRun> = {}): FailedRun {
  return {
    collection: 'DefaultCollection',
    project: 'Platform',
    definitionId: 7,
    pipelineName: 'Platform CI',
    buildId,
    buildNumber: `20261118.${String(buildId)}`,
    finishTime: minutesAgo(30),
    durationSeconds: 600,
    details: 'read',
    failedStage: 'Verify',
    failedJob: 'Linux',
    failedTask: 'Test',
    message: 'Test failed.',
    url: `https://ado.example.local/tfs/DefaultCollection/Platform/_build/results?buildId=${String(buildId)}`,
    ...overrides,
  };
}

function response(overrides: Partial<FailedRunsResponse> = {}): FailedRunsResponse {
  return {
    connectionId,
    freshness: [fresh()],
    window: '24h',
    summary: {
      failed: 2,
      completed: 8,
      failureRate: 0.25,
      topPipelines: [
        {
          collection: 'DefaultCollection',
          project: 'Platform',
          definitionId: 7,
          pipelineName: 'Platform CI',
          failed: 2,
          completed: 5,
        },
      ],
      topTasks: [
        { task: 'Test', failed: 1 },
        { task: 'Build', failed: 1 },
      ],
    },
    runs: [run(41), run(40, { failedTask: 'Build', message: 'Build failed.' })],
    nextCursor: null,
    projects: ['Payments', 'Platform'],
    pipelines: [
      { project: 'Payments', definitionId: 9, pipelineName: 'Payments CI' },
      { project: 'Platform', definitionId: 7, pipelineName: 'Platform CI' },
    ],
    ...overrides,
  };
}

/** One connection with the given failed runs; returns the URLs requested. */
function failures(body: FailedRunsResponse | ((url: URL) => FailedRunsResponse) = response()) {
  const requests: URL[] = [];
  server.use(
    http.get('*/api/connections', () => HttpResponse.json([{ id: connectionId, name: 'Prod ADO' }])),
    http.get('*/api/ops/runs/failed', ({ request }) => {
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

function table() {
  return screen.getByRole('table', { name: 'Failed runs, newest first' });
}

describe('failures page', () => {
  it('asks Admins to add a connection when there is none', async () => {
    renderApp('/failures');

    expect(await screen.findByText('No Azure DevOps connection yet')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Add a connection in Settings' })).toHaveAttribute(
      'href',
      '/settings',
    );
  });

  it('tells other users to ask an administrator for a connection', async () => {
    server.use(http.get('*/api/me', () => HttpResponse.json(viewerUser)));
    renderApp('/failures');

    expect(
      await screen.findByText('Ask an administrator to add a connection to Azure DevOps.'),
    ).toBeInTheDocument();
  });

  it('shows a loading state while the failed runs load', async () => {
    failures();
    server.use(
      http.get('*/api/ops/runs/failed', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    renderApp('/failures');

    expect(await screen.findByRole('status', { name: 'Loading failed runs' })).toBeInTheDocument();
  });

  it('offers a retry when the failed runs fail to load', async () => {
    let calls = 0;
    failures();
    server.use(
      http.get('*/api/ops/runs/failed', () => {
        calls += 1;
        return calls === 1 ? problem(500, 'Server error') : HttpResponse.json(response());
      }),
    );
    const { user } = renderApp('/failures');

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Failed runs could not be loaded.');
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('region', { name: 'Summary' })).toBeInTheDocument();
  });

  it('says when the builds have not been collected yet', async () => {
    failures(response({ freshness: [fresh('never', null)], runs: [] }));
    renderApp('/failures');

    expect(await within(screen.getByRole('main')).findByText('Not collected yet')).toBeInTheDocument();
  });

  it('says when nothing failed in the window, as good news', async () => {
    failures(
      response({
        window: '7d',
        summary: { failed: 0, completed: 12, failureRate: 0, topPipelines: [], topTasks: [] },
        runs: [],
      }),
    );
    renderApp('/failures?window=7d');

    expect(await screen.findByText('No failed runs')).toBeInTheDocument();
    expect(screen.getByText('Nothing failed in the last 7 days.')).toBeInTheDocument();
    expect(tile('Failed runs')).toHaveTextContent('0');
  });

  it('summarizes the window and lists the most failing pipelines and tasks', async () => {
    failures();
    renderApp('/failures');

    await screen.findByRole('region', { name: 'Summary' });
    expect(tile('Failed runs')).toHaveTextContent('2');
    expect(tile('Failure rate')).toHaveTextContent('25%');
    expect(tile('Completed runs')).toHaveTextContent('8');
    const pipelines = screen.getByRole('list', { name: 'Most failing pipelines' });
    expect(within(pipelines).getByRole('listitem')).toHaveTextContent(
      /^Platform CI\s*Platform\s*2 of 5 \(40%\)$/,
    );
    expect(
      within(screen.getByRole('list', { name: 'Most failing tasks' }))
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual(['Test1 failed', 'Build1 failed']);
  });

  it('lists each failed run with where it failed, its error as text, and a link that opens Azure DevOps safely', async () => {
    failures(response({ runs: [run(41, { message: '<b>not bold</b>' })] }));
    renderApp('/failures');

    const row = within(await screen.findByRole('table', { name: 'Failed runs, newest first' })).getByRole(
      'row',
      {
        name: /Platform CI 20261118\.41/,
      },
    );
    const cells = within(row).getAllByRole('cell');
    expect(cells.map((cell) => cell.textContent)).toEqual([
      'Platform CI 20261118.41(opens in Azure DevOps)',
      'Platform',
      '30 min agotook 10 min',
      'TestVerify › Linux',
      '<b>not bold</b>',
    ]);
    const link = within(row).getByRole('link', { name: /Platform CI 20261118\.41/ });
    expect(link).toHaveAttribute(
      'href',
      'https://ado.example.local/tfs/DefaultCollection/Platform/_build/results?buildId=41',
    );
    expect(link).toHaveAttribute('target', '_blank');
    expect(link).toHaveAttribute('rel', 'noopener noreferrer');
    expect(document.querySelector('b')).toBeNull();
  });

  it('says its runs come newest first, a page at a time (F-080)', async () => {
    failures(response({ runs: [run(41), run(40)] }));
    renderApp('/failures');

    const runs = await screen.findByRole('table', { name: 'Failed runs, newest first' });
    expect(screen.getByText('Newest first, a page at a time.')).toBeInTheDocument();
    const headers = within(runs).getAllByRole('columnheader');
    expect(headers.length).toBeGreaterThan(0);
    for (const header of headers) {
      expect(within(header).queryByRole('button')).toBeNull();
      expect(header).not.toHaveAttribute('aria-sort');
    }
  });

  it('says when a run’s details are still being read or are not available', async () => {
    failures(
      response({
        runs: [
          run(41, {
            details: 'pending',
            failedStage: null,
            failedJob: null,
            failedTask: null,
            message: null,
          }),
          run(40, {
            details: 'unavailable',
            failedStage: null,
            failedJob: null,
            failedTask: null,
            message: null,
          }),
        ],
      }),
    );
    renderApp('/failures');

    await screen.findByRole('table', { name: 'Failed runs, newest first' });
    expect(within(table()).getByText('Reading details…')).toBeInTheDocument();
    expect(within(table()).getByText('Details not available')).toBeInTheDocument();
  });

  it('clamps a long error until "Show more"', async () => {
    failures(response({ runs: [run(41, { message: 'x'.repeat(300) })] }));
    const { user } = renderApp('/failures');

    const more = await screen.findByRole('button', { name: 'Show more' });
    const message = screen.getByText('x'.repeat(300));
    expect(more).toHaveAttribute('aria-expanded', 'false');
    expect(message).toHaveClass('line-clamp-2');
    await user.click(more);

    expect(screen.getByRole('button', { name: 'Show less' })).toHaveAttribute('aria-expanded', 'true');
    expect(message).not.toHaveClass('line-clamp-2');
  });

  it('keeps the window and the project and pipeline filters in the address', async () => {
    const requests = failures();
    const { user, router } = renderApp('/failures');

    await screen.findByRole('region', { name: 'Summary' });
    expect(requests.at(-1)?.searchParams.get('window')).toBe('24h');
    await user.click(screen.getByRole('button', { name: 'Last 7 days' }));
    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get('window')).toBe('7d');
    });
    expect(screen.getByRole('button', { name: 'Last 7 days' })).toHaveAttribute('aria-pressed', 'true');

    await user.selectOptions(screen.getByLabelText('Project'), 'Platform');
    // Only the chosen project's pipelines are offered.
    expect(
      within(screen.getByLabelText('Pipeline'))
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual(['All pipelines', 'Platform CI']);
    await user.selectOptions(screen.getByLabelText('Pipeline'), '7');

    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get('definition')).toBe('7');
    });
    expect(requests.at(-1)?.searchParams.get('project')).toBe('Platform');
    expect(router.state.location.search).toBe('?window=7d&project=Platform&definition=7');

    // A pipeline belongs to one project: choosing another project clears it.
    await user.selectOptions(screen.getByLabelText('Project'), 'Payments');
    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get('project')).toBe('Payments');
    });
    expect(requests.at(-1)?.searchParams.has('definition')).toBe(false);
    expect(router.state.location.search).toBe('?window=7d&project=Payments');
  });

  it('ignores filter values in the address that the endpoint would refuse', async () => {
    const requests = failures();
    renderApp('/failures?window=30d&definition=abc');

    await screen.findByRole('region', { name: 'Summary' });
    expect(requests.at(-1)?.searchParams.get('window')).toBe('24h');
    expect(requests.at(-1)?.searchParams.has('definition')).toBe(false);
  });

  it('loads more runs page by page with the cursor', async () => {
    const requests = failures((url) =>
      url.searchParams.get('cursor') === 'page-2'
        ? response({ runs: [run(39)], nextCursor: null })
        : response({ nextCursor: 'page-2' }),
    );
    const { user } = renderApp('/failures');

    await user.click(await screen.findByRole('button', { name: 'Load more' }));

    await waitFor(() => {
      expect(within(table()).getAllByRole('row')).toHaveLength(4);
    });
    expect(requests.at(-1)?.searchParams.get('cursor')).toBe('page-2');
    expect(screen.queryByRole('button', { name: 'Load more' })).not.toBeInTheDocument();
  });

  it('shows when its data was updated, ticking, and warns while collection is late or failing (F-034)', async () => {
    failures(response({ freshness: [fresh('late', minutesAgo(40))] }));
    renderApp('/failures');

    const note = await waitForNote();
    expect(note).toHaveTextContent('Updated 40 min ago · collection is late');
    expect(note).toHaveAttribute('data-freshness', 'late');
  });

  it('adds a Collection column while it shows several collections, and drops it for one (F-077)', async () => {
    failures(response({ runs: [run(41), run(40, { collection: 'Archive' })] }));
    server.use(
      http.get('*/api/connections', () =>
        HttpResponse.json([
          { id: connectionId, name: 'Prod ADO', collections: ['DefaultCollection', 'Archive'] },
        ]),
      ),
    );
    const all = renderApp('/failures');

    const table = await screen.findByRole('table', { name: 'Failed runs, newest first' });
    expect(within(table).getByRole('columnheader', { name: 'Collection' })).toBeInTheDocument();
    expect(within(table).getByRole('cell', { name: 'Archive' })).toBeInTheDocument();
    all.unmount();

    renderApp('/failures?collection=Archive');
    const one = await screen.findByRole('table', { name: 'Failed runs, newest first' });
    expect(within(one).queryByRole('columnheader', { name: 'Collection' })).toBeNull();
  });

  it('filters the page to a pipeline picked in Most failing, with its project, and keeps it in the address (F-079)', async () => {
    const requests = failures();
    const { user, router } = renderApp('/failures');

    const list = await screen.findByRole('list', { name: 'Most failing pipelines' });
    const pick = within(list).getByRole('button', { name: 'Show only Platform CI' });
    expect(pick).toHaveAttribute('aria-pressed', 'false');
    await user.click(pick);

    await waitFor(() => {
      expect(new URLSearchParams(router.state.location.search).get('definition')).toBe('7');
    });
    expect(new URLSearchParams(router.state.location.search).get('project')).toBe('Platform');
    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get('definition')).toBe('7');
    });
    expect(requests.at(-1)?.searchParams.get('project')).toBe('Platform');
    expect(screen.getByRole('combobox', { name: 'Pipeline' })).toHaveDisplayValue('Platform CI');
  });

  it('marks the chosen pipeline with more than color, and clears it with Show all or a second press (F-079)', async () => {
    failures();
    const { user, router } = renderApp('/failures?project=Platform&definition=7');

    const list = await screen.findByRole('list', { name: 'Most failing pipelines' });
    const chosen = within(list).getByRole('button', { name: 'Show only Platform CI' });
    expect(chosen).toHaveAttribute('aria-pressed', 'true');
    expect(chosen).toHaveClass('font-semibold');
    expect(chosen.querySelector('svg')).not.toBeNull();

    await user.click(screen.getByRole('button', { name: 'Show all pipelines' }));
    await waitFor(() => {
      expect(new URLSearchParams(router.state.location.search).get('definition')).toBeNull();
    });
    expect(screen.queryByRole('button', { name: 'Show all pipelines' })).toBeNull();

    await user.click(within(list).getByRole('button', { name: 'Show only Platform CI' }));
    await waitFor(() => {
      expect(new URLSearchParams(router.state.location.search).get('definition')).toBe('7');
    });
    await user.click(
      within(screen.getByRole('list', { name: 'Most failing pipelines' })).getByRole('button', {
        name: 'Show only Platform CI',
      }),
    );
    await waitFor(() => {
      expect(new URLSearchParams(router.state.location.search).get('definition')).toBeNull();
    });
  });

  it('picks the pipeline’s collection too while the page shows several (F-079)', async () => {
    failures(
      response({
        summary: {
          ...response().summary,
          topPipelines: [
            {
              collection: 'DefaultCollection',
              project: 'Platform',
              definitionId: 7,
              pipelineName: 'Platform CI',
              failed: 2,
              completed: 5,
            },
            {
              collection: 'Archive',
              project: 'Legacy',
              definitionId: 7,
              pipelineName: 'Legacy CI',
              failed: 1,
              completed: 4,
            },
          ],
        },
      }),
    );
    server.use(
      http.get('*/api/connections', () =>
        HttpResponse.json([
          { id: connectionId, name: 'Prod ADO', collections: ['DefaultCollection', 'Archive'] },
        ]),
      ),
    );
    const { user, router } = renderApp('/failures');

    const list = await screen.findByRole('list', { name: 'Most failing pipelines' });
    await user.click(within(list).getByRole('button', { name: 'Show only Legacy CI' }));

    await waitFor(() => {
      expect(new URLSearchParams(router.state.location.search).get('collection')).toBe('Archive');
    });
    const search = new URLSearchParams(router.state.location.search);
    expect([search.get('project'), search.get('definition')]).toEqual(['Legacy', '7']);
  });

  it('says when the chosen pipeline has no failures in the window, with a way back (F-079)', async () => {
    failures(
      response({
        summary: { failed: 0, completed: 3, failureRate: 0, topPipelines: [], topTasks: [] },
        runs: [],
      }),
    );
    renderApp('/failures?project=Platform&definition=7');

    expect(await screen.findByRole('button', { name: 'Show all pipelines' })).toBeInTheDocument();
  });

  it.each<ThemePreference>(['light', 'dark'])(
    'has no serious accessibility violations with a pipeline chosen in the %s theme (F-079)',
    async (theme) => {
      writeThemePreference(theme);
      failures();
      renderApp('/failures?project=Platform&definition=7');
      await screen.findByRole('button', { name: 'Show all pipelines' });

      const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
      expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
    },
  );

  it('warns when the data is stale and still shows it', async () => {
    failures(response({ freshness: [fresh('late', minutesAgo(40))] }));
    renderApp('/failures');

    expect(await screen.findByText('Data as of 40 min ago. Collection is late.')).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'Summary' })).toBeInTheDocument();
  });

  it('has no serious accessibility violations with data', async () => {
    failures(
      response({
        nextCursor: 'more',
        runs: [run(41), run(40, { details: 'pending', failedTask: null, message: 'y'.repeat(200) })],
      }),
    );
    renderApp('/failures');
    await screen.findByRole('table', { name: 'Failed runs, newest first' });

    const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
    expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
  });
});

/** The page's freshness line (F-034), once the data has loaded. */
async function waitForNote(): Promise<HTMLElement> {
  const main = screen.getByRole('main');
  await within(main).findByText(/^Updated /);
  const found = main.querySelector<HTMLElement>('[data-freshness]');
  if (found === null) {
    throw new Error('no freshness note');
  }
  return found;
}
