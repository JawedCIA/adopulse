import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import type { CollectionFreshness } from '@/features/ops/api';
import { minutesAgo, problem, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

import type { DeploymentPipelines, DoraResponse, TrendsResponse } from './api';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';

function fresh(
  collectorState: CollectionFreshness['collectorState'] = 'ok',
  asOf: string | null = minutesAgo(0),
): CollectionFreshness {
  return { collection: 'DefaultCollection', asOf, collectorState };
}

function dora(overrides: Partial<DoraResponse> = {}): DoraResponse {
  return {
    connectionId,
    freshness: [fresh()],
    window: '30d',
    status: 'ready',
    current: {
      deployments: 3,
      finishedRuns: 6,
      deploymentsPerWeek: 0.7,
      changeFailureRate: 0.5,
      timeToRestoreHours: 13,
      notRestored: 1,
      pullRequestCycleTimeHours: 36,
    },
    previous: {
      deployments: 1,
      finishedRuns: 1,
      deploymentsPerWeek: 0.2,
      changeFailureRate: 0,
      timeToRestoreHours: null,
      notRestored: 0,
      pullRequestCycleTimeHours: null,
    },
    pipelines: ['Deploy'],
    projects: ['Payments', 'Platform'],
    ...overrides,
  };
}

const trends: TrendsResponse = {
  connectionId,
  freshness: [fresh()],
  deploymentsSetUp: true,
  projects: ['Payments', 'Platform'],
  weeks: [
    {
      start: '2026-11-09',
      runs: 1,
      runSuccessRate: 1,
      medianRunMinutes: 20,
      deployments: 0,
      deploymentFailureRate: null,
      testPassRate: null,
      pullRequestsOpened: 1,
      pullRequestsCompleted: 0,
      pullRequestCycleTimeHours: null,
    },
    {
      start: '2026-11-16',
      runs: 3,
      runSuccessRate: 0.5,
      medianRunMinutes: 30,
      deployments: 1,
      deploymentFailureRate: 0,
      testPassRate: 0.8,
      pullRequestsOpened: 1,
      pullRequestsCompleted: 1,
      pullRequestCycleTimeHours: 48,
    },
  ],
};

const pipelines: DeploymentPipelines = {
  connectionId,
  version: '11111111-1111-4111-8111-111111111111',
  pipelines: [
    {
      collection: 'DefaultCollection',
      project: 'Platform',
      definitionId: 7,
      name: 'Deploy',
      marked: true,
      lastRun: minutesAgo(60),
    },
    {
      collection: 'DefaultCollection',
      project: 'Platform',
      definitionId: 8,
      name: 'CI',
      marked: false,
      lastRun: minutesAgo(30),
    },
    {
      collection: 'DefaultCollection',
      project: 'Payments',
      definitionId: 9,
      name: 'Release',
      marked: false,
      lastRun: minutesAgo(30),
    },
    {
      collection: 'DefaultCollection',
      project: 'Payments',
      definitionId: 10,
      name: 'Nightly',
      marked: false,
      lastRun: minutesAgo(30),
    },
  ],
};

function serve(body: DoraResponse = dora()) {
  const saves: unknown[] = [];
  server.use(
    http.get('*/api/connections', () => HttpResponse.json([{ id: connectionId, name: 'Prod ADO' }])),
    http.get('*/api/insights/dora', () => HttpResponse.json(body)),
    http.get('*/api/insights/trends', () => HttpResponse.json(trends)),
    http.get('*/api/admin/trends/deployment-pipelines', () => HttpResponse.json(pipelines)),
    http.put('*/api/admin/trends/deployment-pipelines', async ({ request }) => {
      saves.push(await request.json());
      return HttpResponse.json(pipelines);
    }),
  );
  return saves;
}

function tile(label: string) {
  return within(screen.getByRole('region', { name: 'DORA metrics' })).getByRole('group', { name: label });
}

describe('trends page', () => {
  it('asks Admins to add a connection when there is none', async () => {
    renderApp('/trends');

    expect(await screen.findByText('No Azure DevOps connection yet')).toBeInTheDocument();
  });

  it('shows a loading state while the metrics load', async () => {
    serve();
    server.use(
      http.get('*/api/insights/dora', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    renderApp('/trends');

    expect(await screen.findByRole('status', { name: 'Loading trends' })).toBeInTheDocument();
  });

  it('offers a retry when the metrics fail to load', async () => {
    let calls = 0;
    serve();
    server.use(
      http.get('*/api/insights/dora', () => {
        calls += 1;
        return calls === 1 ? problem(500, 'Server error') : HttpResponse.json(dora());
      }),
    );
    const { user } = renderApp('/trends');

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Trends could not be loaded.');
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('region', { name: 'DORA metrics' })).toBeInTheDocument();
  });

  it('says when builds have not been collected yet', async () => {
    serve(dora({ freshness: [fresh('never', null)] }));
    renderApp('/trends');

    expect(await within(screen.getByRole('main')).findByText('Not collected yet')).toBeInTheDocument();
  });

  it('shows the four DORA figures with their change in words', async () => {
    serve();
    renderApp('/trends');

    await screen.findByRole('region', { name: 'DORA metrics' });
    expect(tile('Deployment frequency')).toHaveTextContent(
      '0.7 per week3 deployments · up from 0.2 per week',
    );
    expect(tile('Change failure rate')).toHaveTextContent('50%3 of 6 runs failed · up from 0%');
    expect(tile('Time to restore')).toHaveTextContent('13 h1 not restored yet · no earlier figure');
    expect(tile('Pull request cycle time')).toHaveTextContent(
      '36 hmedian, creation to completion · no earlier figure',
    );
    expect(screen.getByText(/Deployments are runs of: Deploy/)).toBeInTheDocument();
  });

  it('asks Admins to choose deployment pipelines when none is marked, and others to ask an administrator', async () => {
    serve(dora({ status: 'notSetUp', pipelines: [] }));
    const { unmount } = renderApp('/trends');

    expect(
      await screen.findByText('Choose which pipelines are deployments to see these figures.'),
    ).toBeInTheDocument();
    unmount();
    server.use(http.get('*/api/me', () => HttpResponse.json(viewerUser)));
    renderApp('/trends');
    expect(
      await screen.findByText('Ask an administrator to mark which pipelines are deployments.'),
    ).toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Deployment pipelines' })).toBeNull();
  });

  it('draws each weekly measure with a label, and as a table on request', async () => {
    serve();
    const { user } = renderApp('/trends');

    expect(await screen.findByRole('img', { name: 'Test pass rate per week' })).toBeInTheDocument();
    const card = screen.getByRole('region', { name: 'Test pass rate' });
    await user.click(within(card).getByRole('button', { name: 'Show as table' }));

    expect(
      within(within(card).getByRole('table'))
        .getAllByRole('row')
        .slice(1)
        .map((row) => row.textContent),
    ).toEqual(['2026-11-09–', '2026-11-1680%']);
  });

  it('sorts its weekly measures by a column, kept in the address (F-080)', async () => {
    serve();
    const { user, router } = renderApp('/trends');

    const card = await screen.findByRole('region', { name: 'Run success rate' });
    await user.click(within(card).getByRole('button', { name: 'Show as table' }));
    const table = within(card).getByRole('table');
    const weeks = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getByRole('rowheader').textContent);
    expect(weeks()).toEqual(['2026-11-09', '2026-11-16']);

    await user.click(within(table).getByRole('button', { name: 'Run success rate' }));

    expect(weeks()).toEqual(['2026-11-16', '2026-11-09']);
    expect(router.state.location.search).toContain('sort.run-success=value%3Aasc');
  });

  it('lets Admins mark deployment pipelines and saves the set with its version', async () => {
    const saves = serve();
    const { user } = renderApp('/trends');

    const picker = await screen.findByRole('region', { name: 'Deployment pipelines' });
    await user.click(await within(picker).findByRole('button', { name: /^Platform/ }));
    await user.click(within(picker).getByRole('checkbox', { name: /CI/ }));
    await user.click(within(picker).getByRole('button', { name: 'Save' }));

    await waitFor(() => {
      expect(saves).toEqual([
        {
          version: pipelines.version,
          pipelines: [
            { collection: 'DefaultCollection', project: 'Platform', definitionId: 7 },
            { collection: 'DefaultCollection', project: 'Platform', definitionId: 8 },
          ],
        },
      ]);
    });
    expect(await within(picker).findByText('Saved.')).toBeInTheDocument();
  });

  it('shows projects closed with how many of their pipelines are marked, and opens them on request', async () => {
    serve();
    const { user } = renderApp('/trends');

    const picker = await screen.findByRole('region', { name: 'Deployment pipelines' });
    const platform = await within(picker).findByRole('button', { name: /^Platform/ });
    const payments = within(picker).getByRole('button', { name: /^Payments/ });
    expect(platform).toHaveTextContent('Platform1 of 2 marked');
    expect(platform).toHaveAttribute('aria-expanded', 'false');
    expect(within(picker).queryByRole('checkbox')).toBeNull();

    await user.click(within(picker).getByRole('button', { name: 'Expand all' }));
    expect(within(picker).getAllByRole('checkbox')).toHaveLength(4);
    expect(payments).toHaveAttribute('aria-expanded', 'true');
    await user.click(within(picker).getByRole('button', { name: 'Collapse all' }));
    expect(within(picker).queryByRole('checkbox')).toBeNull();
  });

  it('marks or clears a whole project at once', async () => {
    const saves = serve();
    const { user } = renderApp('/trends');

    const picker = await screen.findByRole('region', { name: 'Deployment pipelines' });
    await user.click(await within(picker).findByRole('button', { name: /^Payments/ }));
    await user.click(within(picker).getByRole('button', { name: 'Mark all in Payments' }));
    expect(within(picker).getByRole('button', { name: /^Payments/ })).toHaveTextContent('2 of 2 marked');
    await user.click(within(picker).getByRole('button', { name: /^Platform/ }));
    await user.click(within(picker).getByRole('button', { name: 'Clear Platform' }));
    await user.click(within(picker).getByRole('button', { name: 'Save' }));

    await waitFor(() => {
      expect(saves).toEqual([
        {
          version: pipelines.version,
          pipelines: [
            { collection: 'DefaultCollection', project: 'Payments', definitionId: 9 },
            { collection: 'DefaultCollection', project: 'Payments', definitionId: 10 },
          ],
        },
      ]);
    });
  });

  it('finds projects and pipelines by name and opens the ones that match', async () => {
    serve();
    const { user } = renderApp('/trends');

    const picker = await screen.findByRole('region', { name: 'Deployment pipelines' });
    await user.type(await within(picker).findByLabelText('Find a project or pipeline'), 'night');

    expect(within(picker).queryByRole('button', { name: /^Platform/ })).toBeNull();
    expect(
      within(picker)
        .getAllByRole('checkbox')
        .map((box) => box.getAttribute('aria-label') ?? box.closest('label')?.textContent),
    ).toEqual(['Nightly']);
  });

  it('says when another Admin changed the pipelines first', async () => {
    serve();
    server.use(
      http.put('*/api/admin/trends/deployment-pipelines', () => problem(409, 'Changed by someone else')),
    );
    const { user } = renderApp('/trends');

    const picker = await screen.findByRole('region', { name: 'Deployment pipelines' });
    await user.click(await within(picker).findByRole('button', { name: 'Save' }));

    expect(
      await within(picker).findByText(/changed by someone else since you loaded them/),
    ).toBeInTheDocument();
  });

  it('warns when the data is stale and still shows it', async () => {
    serve(dora({ freshness: [fresh('late', minutesAgo(40))] }));
    renderApp('/trends');

    expect(await screen.findByText('Data as of 40 min ago. Collection is late.')).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'DORA metrics' })).toBeInTheDocument();
  });

  it('has no serious accessibility violations with data', async () => {
    serve();
    renderApp('/trends');
    await screen.findByRole('region', { name: 'Deployment pipelines' });

    const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
    expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
  });
});
