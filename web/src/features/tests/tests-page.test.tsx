import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import type { CollectionFreshness } from '@/features/ops/api';
import { minutesAgo, problem, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

import type { TestsResponse } from './api';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';

function fresh(
  collectorState: CollectionFreshness['collectorState'] = 'ok',
  asOf: string | null = minutesAgo(0),
): CollectionFreshness {
  return { collection: 'DefaultCollection', asOf, collectorState };
}

function response(overrides: Partial<TestsResponse> = {}): TestsResponse {
  return {
    connectionId,
    freshness: [fresh()],
    window: '7d',
    summary: { runs: 12, total: 400, passed: 360, failed: 40, notApplicable: 0, passRate: 0.9 },
    pipelines: [
      {
        collection: 'DefaultCollection',
        project: 'Platform',
        definitionId: 8,
        pipelineName: 'Platform Nightly',
        runs: 2,
        total: 100,
        passed: 70,
        failed: 30,
        passRate: 0.7,
      },
      {
        collection: 'DefaultCollection',
        project: 'Platform',
        definitionId: 7,
        pipelineName: 'Platform CI',
        runs: 10,
        total: 300,
        passed: 290,
        failed: 10,
        passRate: 290 / 300,
      },
    ],
    trend: [
      { date: '2026-11-18', runs: 0, passRate: null },
      { date: '2026-11-19', runs: 12, passRate: 0.9 },
    ],
    flaky: {
      available: true,
      count: 1,
      tests: [
        {
          collection: 'DefaultCollection',
          project: 'Platform',
          pipelineName: 'Platform CI',
          testName: 'Orders_Retry_Flaky007',
          containerName: 'PlatformCI.Tests.dll',
          passed: 7,
          failed: 3,
          flakiness: 0.3,
          flakyMarks: 0,
        },
      ],
    },
    projects: ['Payments', 'Platform'],
    pipelineChoices: [
      { project: 'Payments', definitionId: 9, pipelineName: 'Payments CI' },
      { project: 'Platform', definitionId: 7, pipelineName: 'Platform CI' },
      { project: 'Platform', definitionId: 8, pipelineName: 'Platform Nightly' },
    ],
    ...overrides,
  };
}

function tests(body: TestsResponse | ((url: URL) => TestsResponse) = response()) {
  const requests: URL[] = [];
  server.use(
    http.get('*/api/connections', () => HttpResponse.json([{ id: connectionId, name: 'Prod ADO' }])),
    http.get('*/api/insights/tests', ({ request }) => {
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

describe('tests page', () => {
  it('asks Admins to add a connection when there is none', async () => {
    renderApp('/tests');

    expect(await screen.findByText('No Azure DevOps connection yet')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Add a connection in Settings' })).toHaveAttribute(
      'href',
      '/settings',
    );
  });

  it('tells other users to ask an administrator for a connection', async () => {
    server.use(http.get('*/api/me', () => HttpResponse.json(viewerUser)));
    renderApp('/tests');

    expect(
      await screen.findByText('Ask an administrator to add a connection to Azure DevOps.'),
    ).toBeInTheDocument();
  });

  it('shows a loading state while the results load', async () => {
    tests();
    server.use(
      http.get('*/api/insights/tests', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    renderApp('/tests');

    expect(await screen.findByRole('status', { name: 'Loading tests' })).toBeInTheDocument();
  });

  it('offers a retry when the results fail to load', async () => {
    let calls = 0;
    tests();
    server.use(
      http.get('*/api/insights/tests', () => {
        calls += 1;
        return calls === 1 ? problem(500, 'Server error') : HttpResponse.json(response());
      }),
    );
    const { user } = renderApp('/tests');

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Test results could not be loaded.');
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('region', { name: 'Summary' })).toBeInTheDocument();
  });

  it('says when the test runs have not been collected yet', async () => {
    tests(response({ freshness: [fresh('never', null)] }));
    renderApp('/tests');

    expect(await within(screen.getByRole('main')).findByText('Not collected yet')).toBeInTheDocument();
  });

  it('says when no test runs finished in the window', async () => {
    tests(
      response({
        window: '30d',
        summary: { runs: 0, total: 0, passed: 0, failed: 0, notApplicable: 0, passRate: null },
        pipelines: [],
        flaky: { available: true, count: 0, tests: [] },
      }),
    );
    renderApp('/tests?window=30d');

    expect(await screen.findByText('No test runs')).toBeInTheDocument();
    expect(screen.getByText('No automated test runs finished in the last 30 days.')).toBeInTheDocument();
  });

  it('summarizes the pass rate, runs, failed tests, and flaky tests', async () => {
    tests();
    renderApp('/tests');

    await screen.findByRole('region', { name: 'Summary' });
    expect(tile('Pass rate')).toHaveTextContent('90%');
    expect(tile('Test runs')).toHaveTextContent('12');
    expect(tile('Failed tests')).toHaveTextContent('40');
    expect(tile('Flaky tests')).toHaveTextContent('1');
  });

  it('draws the daily pass rate with a label, and shows it as a table on request', async () => {
    tests();
    const { user } = renderApp('/tests');

    expect(
      await screen.findByRole('img', {
        name: 'Daily test pass rate for the last 7 days: 1 days with test runs, overall 90%',
      }),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Show as table' }));

    const table = screen.getByRole('table', { name: 'Pass rate by day' });
    expect(
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => row.textContent),
    ).toEqual(['2026-11-180—', '2026-11-191290%']);
  });

  it('lists pipelines worst first and flaky tests with how often they fail', async () => {
    tests();
    renderApp('/tests');

    const pipelines = await screen.findByRole('table', { name: 'Pipelines by test pass rate, worst first' });
    expect(
      within(pipelines)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getAllByRole('cell')[0]?.textContent),
    ).toEqual(['Platform NightlyPlatform', 'Platform CIPlatform']);
    const flaky = screen.getByRole('table', { name: 'Flaky tests, most failures first' });
    expect(
      within(flaky)
        .getAllByRole('cell')
        .map((cell) => cell.textContent),
    ).toEqual(['Orders_Retry_Flaky007PlatformCI.Tests.dll', 'Platform CIPlatform', '7', '3', '30% of runs']);
  });

  it('sorts its days by a column, kept in the address (F-080)', async () => {
    tests();
    const { user, router } = renderApp('/tests');

    await user.click(await screen.findByRole('button', { name: 'Show as table' }));
    const table = screen.getByRole('table', { name: 'Pass rate by day' });
    const days = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getByRole('rowheader').textContent);
    expect(days()).toEqual(['2026-11-18', '2026-11-19']);

    await user.click(within(table).getByRole('button', { name: 'Pass rate' }));

    // A day without runs has no pass rate, so it goes last.
    expect(days()).toEqual(['2026-11-19', '2026-11-18']);
    expect(router.state.location.search).toContain('sort.trend=passRate%3Aasc');
  });

  it('sorts its pipelines by a column, kept in the address (F-080)', async () => {
    tests();
    const { user, router } = renderApp('/tests');

    const table = await screen.findByRole('table', { name: 'Pipelines by test pass rate, worst first' });
    const names = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getAllByRole('cell')[0]?.textContent);
    expect(names()).toEqual(['Platform NightlyPlatform', 'Platform CIPlatform']);

    await user.click(within(table).getByRole('button', { name: 'Pipeline' }));

    expect(names()).toEqual(['Platform CIPlatform', 'Platform NightlyPlatform']);
    expect(router.state.location.search).toContain('sort.test-pipelines=pipeline%3Aasc');
  });

  it('sorts its flaky tests by a column, kept in the address (F-080)', async () => {
    const base = response();
    const first = base.flaky.tests[0];
    if (first === undefined) {
      throw new Error('The fixture has a flaky test.');
    }
    tests(
      response({
        flaky: {
          available: true,
          count: 2,
          tests: [first, { ...first, testName: 'Alpha_Login_Flaky', failed: 2 }],
        },
      }),
    );
    const { user, router } = renderApp('/tests');

    const table = await screen.findByRole('table', { name: 'Flaky tests, most failures first' });
    const names = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getAllByRole('cell')[0]?.textContent);
    expect(names()).toEqual([
      'Orders_Retry_Flaky007PlatformCI.Tests.dll',
      'Alpha_Login_FlakyPlatformCI.Tests.dll',
    ]);

    await user.click(within(table).getByRole('button', { name: 'Test' }));

    expect(names()).toEqual([
      'Alpha_Login_FlakyPlatformCI.Tests.dll',
      'Orders_Retry_Flaky007PlatformCI.Tests.dll',
    ]);
    expect(router.state.location.search).toContain('sort.flaky=test%3Aasc');
  });

  it('says flaky tests need Analytics where the server has none', async () => {
    tests(response({ flaky: { available: false, count: 0, tests: [] } }));
    renderApp('/tests');

    expect(
      await screen.findByText(
        /Flaky tests need Analytics\. Test connection did not find Analytics on this server/,
      ),
    ).toBeInTheDocument();
    expect(tile('Flaky tests')).toHaveTextContent('—');
  });

  it('keeps the window and the project and pipeline filters in the address', async () => {
    const requests = tests();
    const { user, router } = renderApp('/tests');

    await screen.findByRole('region', { name: 'Summary' });
    expect(requests.at(-1)?.searchParams.get('window')).toBe('7d');
    await user.click(screen.getByRole('button', { name: 'Last 30 days' }));
    await user.selectOptions(screen.getByLabelText('Project'), 'Platform');
    expect(
      within(screen.getByLabelText('Pipeline'))
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual(['All pipelines', 'Platform CI', 'Platform Nightly']);
    await user.selectOptions(screen.getByLabelText('Pipeline'), '8');

    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get('definition')).toBe('8');
    });
    expect(router.state.location.search).toBe('?window=30d&project=Platform&definition=8');

    await user.selectOptions(screen.getByLabelText('Project'), 'Payments');
    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get('project')).toBe('Payments');
    });
    expect(requests.at(-1)?.searchParams.has('definition')).toBe(false);
  });

  it('ignores filter values in the address that the endpoint would refuse', async () => {
    const requests = tests();
    renderApp('/tests?window=24h&definition=abc');

    await screen.findByRole('region', { name: 'Summary' });
    expect(requests.at(-1)?.searchParams.get('window')).toBe('7d');
    expect(requests.at(-1)?.searchParams.has('definition')).toBe(false);
  });

  it('warns when the data is stale and still shows it', async () => {
    tests(response({ freshness: [fresh('late', minutesAgo(40))] }));
    renderApp('/tests');

    expect(await screen.findByText('Data as of 40 min ago. Collection is late.')).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'Summary' })).toBeInTheDocument();
  });

  it('has no serious accessibility violations with data', async () => {
    tests();
    renderApp('/tests');
    await screen.findByRole('table', { name: 'Flaky tests, most failures first' });

    const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
    expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
  });
});
