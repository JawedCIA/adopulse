import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import type { CollectionFreshness } from '@/features/ops/api';
import { minutesAgo, problem, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

import type { PipelineStage, RunningPipeline } from './api';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';

function fresh(
  collectorState: CollectionFreshness['collectorState'] = 'ok',
  asOf: string | null = minutesAgo(0),
): CollectionFreshness {
  return { collection: 'DefaultCollection', asOf, collectorState };
}

function stage(name: string, order: number, state: string, result: string | null = null): PipelineStage {
  return { name, order, state, result };
}

function run(overrides: Partial<RunningPipeline> = {}): RunningPipeline {
  return {
    collection: 'DefaultCollection',
    project: 'Platform',
    definitionId: 7,
    pipelineName: 'Platform CI',
    buildId: 41,
    buildNumber: '20261118.41',
    startTime: minutesAgo(12),
    elapsedSeconds: 720,
    typicalSeconds: 600,
    stuck: false,
    url: 'https://ado.example.local/tfs/DefaultCollection/Platform/_build/results?buildId=41',
    stages: [stage('Build', 1, 'completed', 'succeeded'), stage('Deploy', 2, 'inProgress')],
    ...overrides,
  };
}

/** One connection with the given runs; returns the URLs requested. */
function pipelines(
  runs: RunningPipeline[],
  freshness: CollectionFreshness[] = [fresh()],
  projects = ['Payments', 'Platform'],
) {
  const requests: URL[] = [];
  server.use(
    http.get('*/api/connections', () => HttpResponse.json([{ id: connectionId, name: 'Prod ADO' }])),
    http.get('*/api/ops/runs/running', ({ request }) => {
      const url = new URL(request.url);
      requests.push(url);
      const project = url.searchParams.get('project');
      return HttpResponse.json({
        connectionId,
        freshness,
        projects,
        runs:
          project === null
            ? runs
            : runs.filter((item) => item.project.toLowerCase() === project.toLowerCase()),
      });
    }),
  );
  return requests;
}

describe('pipelines page', () => {
  it('asks Admins to add a connection when there is none', async () => {
    renderApp('/pipelines');

    expect(await screen.findByText('No Azure DevOps connection yet')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Add a connection in Settings' })).toHaveAttribute(
      'href',
      '/settings',
    );
  });

  it('tells other users to ask an administrator for a connection', async () => {
    server.use(http.get('*/api/me', () => HttpResponse.json(viewerUser)));
    renderApp('/pipelines');

    expect(
      await screen.findByText('Ask an administrator to add a connection to Azure DevOps.'),
    ).toBeInTheDocument();
  });

  it('shows a loading state while the runs load', async () => {
    pipelines([]);
    server.use(
      http.get('*/api/ops/runs/running', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    renderApp('/pipelines');

    expect(await screen.findByRole('status', { name: 'Loading pipelines' })).toBeInTheDocument();
  });

  it('offers a retry when the runs fail to load', async () => {
    let calls = 0;
    pipelines([run()]);
    server.use(
      http.get('*/api/ops/runs/running', () => {
        calls += 1;
        return calls === 1
          ? problem(500, 'Server error')
          : HttpResponse.json({ connectionId, freshness: [fresh()], projects: ['Platform'], runs: [run()] });
      }),
    );
    const { user } = renderApp('/pipelines');

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Running pipelines could not be loaded.');
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('heading', { name: 'Platform CI #20261118.41' })).toBeInTheDocument();
  });

  it('says when the builds have not been collected yet', async () => {
    pipelines([], [fresh('never', null)]);
    renderApp('/pipelines');

    expect(await within(screen.getByRole('main')).findByText('Not collected yet')).toBeInTheDocument();
  });

  it('says when nothing is running', async () => {
    pipelines([]);
    renderApp('/pipelines');

    expect(await screen.findByText('Nothing is running right now.')).toBeInTheDocument();
  });

  it('sums up the runs in tiles: running, stuck, over typical, and the longest', async () => {
    pipelines([
      run({ buildId: 1, buildNumber: '1', stuck: true, startTime: minutesAgo(45), typicalSeconds: 1200 }),
      run({ buildId: 2, buildNumber: '2', startTime: minutesAgo(12) }),
      run({ buildId: 3, buildNumber: '3', startTime: minutesAgo(3) }),
    ]);
    renderApp('/pipelines');

    const summary = within(await screen.findByRole('region', { name: 'Summary' }));
    expect(summary.getByRole('group', { name: 'Running' })).toHaveTextContent('Running3');
    expect(summary.getByRole('group', { name: 'Stuck' })).toHaveTextContent('Stuck1');
    expect(summary.getByRole('group', { name: 'Over typical' })).toHaveTextContent('Over typical1');
    expect(summary.getByRole('group', { name: 'Longest' })).toHaveTextContent('Longest45 min');
  });

  it('shows runs needing attention as cards, stuck first, with a link and elapsed against typical time', async () => {
    pipelines([
      run({ buildId: 2, buildNumber: '2', startTime: minutesAgo(12) }),
      run({ buildId: 1, buildNumber: '1', stuck: true, startTime: minutesAgo(45), typicalSeconds: 1200 }),
      run({ buildId: 3, buildNumber: '3', startTime: minutesAgo(3) }),
    ]);
    renderApp('/pipelines');

    const attention = await screen.findByRole('region', { name: 'Needs attention' });
    const cards = within(attention).getAllByRole('article');
    expect(cards.map((item) => item.getAttribute('aria-label'))).toEqual([
      'Platform CI #1',
      'Platform CI #2',
    ]);
    const stuck = within(screen.getByRole('article', { name: 'Platform CI #1' }));
    expect(stuck.getByText('Stuck')).toBeInTheDocument();
    expect(stuck.getByText('Running 45 min, usually 20 min')).toBeInTheDocument();
    const over = within(screen.getByRole('article', { name: 'Platform CI #2' }));
    expect(over.getByText('Over typical')).toBeInTheDocument();
    expect(over.getByText('Platform')).toBeInTheDocument();
    expect(over.getByRole('link', { name: 'Open Platform CI #2 in Azure DevOps' })).toHaveAttribute(
      'href',
      'https://ado.example.local/tfs/DefaultCollection/Platform/_build/results?buildId=41',
    );
  });

  it('says so calmly when every run is within its usual time', async () => {
    pipelines([run({ startTime: minutesAgo(2) })]);
    renderApp('/pipelines');

    expect(await screen.findByText('All runs are within their usual time.')).toBeInTheDocument();
  });

  it('shows at most six cards and points to the table for the rest', async () => {
    pipelines(
      Array.from({ length: 8 }, (_, index) =>
        run({ buildId: index + 1, buildNumber: String(index + 1), startTime: minutesAgo(15 + index) }),
      ),
    );
    renderApp('/pipelines');

    const attention = await screen.findByRole('region', { name: 'Needs attention' });
    expect(within(attention).getAllByRole('article')).toHaveLength(6);
    expect(within(attention).getByText('And 2 more in the table below.')).toBeInTheDocument();
  });

  it('draws a stage strip that names every stage and its state in text', async () => {
    pipelines([
      run({
        stages: [
          stage('Build', 1, 'completed', 'succeeded'),
          stage('Test', 2, 'completed', 'succeededWithIssues'),
          stage('Scan', 3, 'completed', 'failed'),
          stage('Package', 4, 'completed', 'canceled'),
          stage('Smoke', 5, 'completed', 'skipped'),
          stage('Deploy', 6, 'inProgress'),
          stage('Verify', 7, 'pending'),
        ],
      }),
    ]);
    renderApp('/pipelines');

    const strip = await screen.findByRole('list', { name: 'Stages of Platform CI #20261118.41' });
    expect(
      within(strip)
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual([
      'BuildSucceeded',
      'TestSucceeded with issues',
      'ScanFailed',
      'PackageCanceled',
      'SmokeSkipped',
      'DeployRunning',
      'VerifyPending',
    ]);
  });

  it('lists every run in the table, longest first, with stages, status, and link', async () => {
    pipelines([
      run({
        buildId: 1,
        buildNumber: '1',
        startTime: minutesAgo(2),
        stages: [stage('Build', 1, 'inProgress')],
      }),
      run({ buildId: 2, buildNumber: '2', startTime: minutesAgo(30), stuck: true }),
      run({ buildId: 3, buildNumber: '3', startTime: minutesAgo(1), typicalSeconds: null }),
    ]);
    renderApp('/pipelines');

    const table = await screen.findByRole('table', { name: 'Running pipelines' });
    const rows = within(table).getAllByRole('row').slice(1);
    expect(rows.map((row) => within(row).getAllByRole('cell')[0]?.textContent)).toEqual([
      'Platform CI #2',
      'Platform CI #1',
      'Platform CI #3',
    ]);
    const [stuck, onTime, noHistory] = rows;
    expect(stuck).toHaveTextContent('Stuck');
    expect(onTime).toHaveTextContent('On time');
    expect(onTime).toHaveTextContent('Build: Running');
    expect(noHistory).toHaveTextContent('No history');
    expect(
      within(table).getByRole('link', { name: 'Open Platform CI #1 in Azure DevOps' }),
    ).toBeInTheDocument();
  });

  it('sorts its runs by a column, kept in the address (F-080)', async () => {
    pipelines([
      run({ buildId: 1, buildNumber: '1', pipelineName: 'Zeta CI', startTime: minutesAgo(30) }),
      run({ buildId: 2, buildNumber: '2', pipelineName: 'alpha CI', startTime: minutesAgo(2) }),
      run({ buildId: 3, buildNumber: '3', pipelineName: 'Mid CI', startTime: minutesAgo(10) }),
    ]);
    const { user, router } = renderApp('/pipelines');

    const table = await screen.findByRole('table', { name: 'Running pipelines' });
    const names = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getAllByRole('cell')[0]?.textContent);
    expect(names()).toEqual(['Zeta CI #1', 'Mid CI #3', 'alpha CI #2']);

    await user.click(within(table).getByRole('button', { name: 'Pipeline' }));

    expect(names()).toEqual(['alpha CI #2', 'Mid CI #3', 'Zeta CI #1']);
    expect(router.state.location.search).toContain('sort.runs=pipeline%3Aasc');
  });

  it('sorts its runs by status worst first, not alphabetically (F-080)', async () => {
    pipelines([
      run({ buildId: 1, buildNumber: '1', pipelineName: 'On time', startTime: minutesAgo(1) }),
      run({
        buildId: 2,
        buildNumber: '2',
        pipelineName: 'New',
        startTime: minutesAgo(2),
        typicalSeconds: null,
      }),
      run({ buildId: 3, buildNumber: '3', pipelineName: 'Over', startTime: minutesAgo(15) }),
      run({ buildId: 4, buildNumber: '4', pipelineName: 'Stuck', startTime: minutesAgo(3), stuck: true }),
    ]);
    const { user } = renderApp('/pipelines');

    const table = await screen.findByRole('table', { name: 'Running pipelines' });
    const names = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getAllByRole('cell')[0]?.textContent);

    await user.click(within(table).getByRole('button', { name: 'Status' }));
    expect(names()).toEqual(['Stuck #4', 'Over #3', 'On time #1', 'New #2']);

    await user.click(within(table).getByRole('button', { name: 'Status' }));
    expect(names()).toEqual(['New #2', 'On time #1', 'Over #3', 'Stuck #4']);
  });

  it('shows 25 runs per page and filters by pipeline name', async () => {
    pipelines(
      Array.from({ length: 30 }, (_, index) =>
        run({
          buildId: index + 1,
          buildNumber: String(index + 1),
          pipelineName: index === 0 ? 'Mobile Release' : 'Platform CI',
          startTime: minutesAgo(1 + index),
        }),
      ),
    );
    const { user } = renderApp('/pipelines');

    const table = await screen.findByRole('table', { name: 'Running pipelines' });
    expect(within(table).getAllByRole('row').slice(1)).toHaveLength(25);
    expect(screen.getByText('1–25 of 30')).toBeInTheDocument();

    await user.type(screen.getByLabelText('Filter by pipeline'), 'mobile');

    expect(
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getAllByRole('cell')[0]?.textContent),
    ).toEqual(['Mobile Release #1']);
  });

  it('groups the table by project under collapsible headings and keeps the choice in the address', async () => {
    pipelines([
      run({ buildId: 1, buildNumber: '1', project: 'Platform', startTime: minutesAgo(2) }),
      run({ buildId: 2, buildNumber: '2', project: 'Platform', startTime: minutesAgo(30), stuck: true }),
      run({
        buildId: 3,
        buildNumber: '3',
        project: 'Payments',
        pipelineName: 'Payments CI',
        startTime: minutesAgo(3),
      }),
    ]);
    const { user, router } = renderApp('/pipelines');

    const table = await screen.findByRole('table', { name: 'Running pipelines' });
    await user.click(screen.getByRole('checkbox', { name: 'Group by project' }));

    expect(router.state.location.search).toBe('?group=project');
    const headings = within(table).getAllByRole('button', { expanded: true });
    expect(headings.map((heading) => heading.textContent)).toEqual([
      'Payments· 1 running',
      'Platform· 2 running1 stuck',
    ]);
    expect(screen.queryByRole('navigation', { name: 'Run pages' })).not.toBeInTheDocument();

    await user.click(within(table).getByRole('button', { name: /^Platform/ }));

    expect(within(table).getByRole('button', { name: /^Platform/ })).toHaveAttribute(
      'aria-expanded',
      'false',
    );
    expect(within(table).queryByText('Platform CI #1')).not.toBeInTheDocument();
    expect(within(table).getByText('Payments CI #3')).toBeInTheDocument();
  });

  it('tints stuck and over typical runs, in the table and on the cards', async () => {
    pipelines([
      run({ buildId: 1, buildNumber: '1', stuck: true, startTime: minutesAgo(30) }),
      run({ buildId: 2, buildNumber: '2', startTime: minutesAgo(12) }),
      run({ buildId: 3, buildNumber: '3', startTime: minutesAgo(2) }),
    ]);
    renderApp('/pipelines');

    const table = await screen.findByRole('table', { name: 'Running pipelines' });
    const rows = within(table).getAllByRole('row').slice(1);
    expect(rows[0]).toHaveClass('bg-warning/15');
    expect(rows[1]).toHaveClass('bg-warning/[0.07]');
    expect(rows[2]?.className).not.toMatch(/bg-warning/);
    expect(screen.getByRole('article', { name: 'Platform CI #1' }).parentElement).toHaveClass(
      'bg-warning/15',
    );
  });

  it('flashes nothing on first load, then a new run once with a New chip and a run newly needing attention once', async () => {
    const runs = [run({ buildId: 1, buildNumber: '1', startTime: minutesAgo(2) })];
    pipelines(runs);
    const { queryClient } = renderApp('/pipelines');

    const table = await screen.findByRole('table', { name: 'Running pipelines' });
    expect(within(table).queryByText('New')).not.toBeInTheDocument();
    expect(within(table).getAllByRole('row')[1]).not.toHaveClass('app-arrive');

    // The next refresh brings a new run, and the first one has become stuck.
    runs.splice(0, 1, run({ buildId: 1, buildNumber: '1', startTime: minutesAgo(2), stuck: true }));
    runs.push(run({ buildId: 2, buildNumber: '2', startTime: minutesAgo(1) }));
    await queryClient.invalidateQueries();

    const fresh = (await within(table).findByText('Platform CI #2')).closest('tr');
    expect(fresh).toHaveClass('app-arrive');
    expect(within(fresh as HTMLElement).getByText('New')).toBeInTheDocument();
    expect(screen.getByRole('article', { name: 'Platform CI #1' }).parentElement).toHaveClass('app-alert');
    expect(within(table).getByText('Platform CI #1').closest('tr')).not.toHaveClass('app-arrive');
  });

  it('filters by project and keeps the choice in the address', async () => {
    const requests = pipelines([
      run(),
      run({ buildId: 50, buildNumber: '50', project: 'Payments', pipelineName: 'Payments CI' }),
    ]);
    const { user, router } = renderApp('/pipelines');

    await screen.findByRole('heading', { name: 'Payments CI #50' });
    await user.selectOptions(screen.getByLabelText('Project'), 'Payments');

    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get('project')).toBe('Payments');
    });
    expect(router.state.location.search).toBe('?project=Payments');
    expect(await screen.findByRole('heading', { name: 'Payments CI #50' })).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.queryByRole('heading', { name: 'Platform CI #20261118.41' })).not.toBeInTheDocument();
    });
  });

  it('opens on the project named in the address', async () => {
    const requests = pipelines([run()]);
    renderApp('/pipelines?project=Platform');

    expect(await screen.findByLabelText('Project')).toHaveValue('Platform');
    expect(requests.at(-1)?.searchParams.get('project')).toBe('Platform');
  });

  it('shows when its data was updated, ticking, and warns while collection is late or failing (F-034)', async () => {
    pipelines([run()], [fresh('failing', minutesAgo(9))]);
    renderApp('/pipelines');

    const note = await waitForNote();
    expect(note).toHaveTextContent('Updated 9 min ago · collection is failing');
    expect(note).toHaveAttribute('data-freshness', 'failing');
  });

  it('warns when the data is stale and still shows it', async () => {
    pipelines([run()], [fresh('failing', minutesAgo(9))]);
    renderApp('/pipelines');

    expect(await screen.findByText('Data as of 9 min ago. Collection is failing.')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Platform CI #20261118.41' })).toBeInTheDocument();
  });

  it('has no serious accessibility violations with data', async () => {
    pipelines([run({ stuck: true }), run({ buildId: 42, buildNumber: '42', typicalSeconds: null })]);
    renderApp('/pipelines');
    await screen.findByRole('table', { name: 'Running pipelines' });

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
