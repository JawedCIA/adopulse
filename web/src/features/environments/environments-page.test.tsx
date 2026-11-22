import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import type { CollectionFreshness } from '@/features/ops/api';
import { minutesAgo, problem, server } from '@/test/msw';
import { renderApp } from '@/test/render-app';

import type { EnvironmentSummary, EnvironmentsResponse } from './api';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';

function fresh(
  collectorState: CollectionFreshness['collectorState'] = 'ok',
  asOf: string | null = minutesAgo(0),
): CollectionFreshness {
  return { collection: 'DefaultCollection', asOf, collectorState };
}

function environments(overrides: Partial<EnvironmentsResponse> = {}): EnvironmentsResponse {
  return {
    connectionId,
    freshness: [fresh()],
    window: '30d',
    environments: [
      {
        collection: 'DefaultCollection',
        project: 'Payments',
        kind: 'yaml',
        environmentId: 4,
        name: 'Dev',
        deployments: 40,
        successRate: 0.95,
        lastDeployment: { finishTime: minutesAgo(30), pipeline: 'Payments deploy', result: 'succeeded' },
        medianHoursBetween: 0.5,
        rank: null,
        releasePipeline: null,
      },
      {
        collection: 'DefaultCollection',
        project: 'Payments',
        kind: 'release',
        environmentId: 5,
        name: 'Production',
        deployments: 12,
        successRate: 0.75,
        lastDeployment: { finishTime: minutesAgo(180), pipeline: 'Payments deploy', result: 'failed' },
        medianHoursBetween: 60,
        rank: 2,
        releasePipeline: 'Payments Release',
      },
      {
        collection: 'DefaultCollection',
        project: 'Billing',
        kind: 'yaml',
        environmentId: 106,
        name: 'Sandbox',
        deployments: 0,
        successRate: null,
        lastDeployment: null,
        medianHoursBetween: null,
        rank: null,
        releasePipeline: null,
      },
    ],
    names: [
      { name: 'Dev', environments: 1, deployments: 40, successRate: 0.95, weekly: [18, 22] },
      { name: 'Production', environments: 1, deployments: 12, successRate: 0.75, weekly: [5, 7] },
      { name: 'Sandbox', environments: 1, deployments: 0, successRate: null, weekly: [0, 0] },
    ],
    weeks: ['2026-11-09', '2026-11-16'],
    environmentNames: ['Dev', 'Production', 'Sandbox'],
    projects: ['Billing', 'Payments'],
    collections: ['DefaultCollection'],
    flows: [],
    ...overrides,
  };
}

/** The flows the API would build from the environments above. */
function withFlows(body: EnvironmentsResponse): EnvironmentsResponse {
  const [dev, production, sandbox] = body.environments as [
    EnvironmentSummary,
    EnvironmentSummary,
    EnvironmentSummary,
  ];
  return {
    ...body,
    flows: [
      {
        collection: 'DefaultCollection',
        project: 'Billing',
        kind: 'yaml',
        pipeline: null,
        orderFromNames: true,
        stages: [sandbox],
      },
      {
        collection: 'DefaultCollection',
        project: 'Payments',
        kind: 'yaml',
        pipeline: null,
        orderFromNames: true,
        stages: [dev],
      },
      {
        collection: 'DefaultCollection',
        project: 'Payments',
        kind: 'release',
        pipeline: 'Payments Release',
        orderFromNames: false,
        stages: [
          { ...dev, kind: 'release', environmentId: 4, rank: 1, releasePipeline: 'Payments Release' },
          production,
        ],
      },
    ],
  };
}

function serve(body: EnvironmentsResponse = withFlows(environments())) {
  const requests: URLSearchParams[] = [];
  server.use(
    http.get('*/api/connections', () => HttpResponse.json([{ id: connectionId, name: 'Prod ADO' }])),
    http.get('*/api/insights/environments', ({ request }) => {
      requests.push(new URL(request.url).searchParams);
      return HttpResponse.json(body);
    }),
  );
  return requests;
}

describe('environments page', () => {
  it('asks Admins to add a connection when there is none', async () => {
    renderApp('/environments');

    expect(await screen.findByText('No Azure DevOps connection yet')).toBeInTheDocument();
  });

  it('shows a loading state while the deployments load', async () => {
    serve();
    server.use(
      http.get('*/api/insights/environments', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    renderApp('/environments');

    expect(await screen.findByRole('status', { name: 'Loading environments' })).toBeInTheDocument();
  });

  it('offers a retry when the deployments fail to load', async () => {
    let calls = 0;
    serve();
    server.use(
      http.get('*/api/insights/environments', () => {
        calls += 1;
        return calls === 1 ? problem(500, 'Server error') : HttpResponse.json(environments());
      }),
    );
    const { user } = renderApp('/environments');

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Environments could not be loaded.');
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('region', { name: 'Environments by name' })).toBeInTheDocument();
  });

  it('says when deployments have not been collected yet', async () => {
    serve(
      environments({ freshness: [fresh('never', null)], environments: [], names: [], environmentNames: [] }),
    );
    renderApp('/environments');

    expect(await screen.findByText('Not collected yet')).toBeInTheDocument();
  });

  it('explains that there are no environments when the collector found none', async () => {
    serve(
      environments({ freshness: [fresh('ok', null)], environments: [], names: [], environmentNames: [] }),
    );
    renderApp('/environments');

    expect(await screen.findByText('No environments found')).toBeInTheDocument();
    expect(screen.getByText(/YAML pipelines that deploy to Azure DevOps environments/)).toBeInTheDocument();
  });

  it('shows a tile per environment name with its deployments and success rate', async () => {
    serve();
    renderApp('/environments');

    const names = await screen.findByRole('region', { name: 'Environments by name' });
    expect(within(names).getByRole('group', { name: 'Dev' })).toHaveTextContent(
      'Dev4095% successful · 1 environment',
    );
    expect(within(names).getByRole('group', { name: 'Production' })).toHaveTextContent(
      'Production1275% successful · 1 environment',
    );
    expect(within(names).getByRole('group', { name: 'Sandbox' })).toHaveTextContent(
      'Sandbox0no deployments · 1 environment',
    );
  });

  it('draws weekly deployments per environment name, and as a table on request', async () => {
    serve();
    const { user } = renderApp('/environments');

    expect(
      await screen.findByRole('img', { name: 'Deployments per week by environment' }),
    ).toBeInTheDocument();
    const card = screen.getByRole('region', { name: 'Deployments per week' });
    await user.click(within(card).getByRole('button', { name: 'Show as table' }));

    const table = within(card).getByRole('table');
    expect(
      within(table)
        .getAllByRole('columnheader')
        .map((header) => header.textContent),
    ).toEqual(['Week of', 'Dev', 'Production', 'Sandbox']);
    expect(
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => row.textContent),
    ).toEqual(['2026-11-091850', '2026-11-162270']);
  });

  it('lists every environment with its project, deployments, success rate, last deployment, and time between', async () => {
    serve();
    renderApp('/environments');

    const table = await screen.findByRole('table', { name: 'Every environment' });
    const rows = within(table)
      .getAllByRole('row')
      .slice(1)
      .map((row) => row.textContent);
    expect(rows).toEqual([
      'PaymentsDevYAML environment4095%Succeeded30 min ago · Payments deploy30 min',
      'PaymentsProductionClassic release stage · Payments Release1275%Failed3 h ago · Payments deploy2.5 d',
      'BillingSandboxYAML environment0–None yet–',
    ]);
  });

  it('keeps the window, kind, collection, project, and environment filters in the address and asks for them', async () => {
    const requests = serve(withFlows(environments({ collections: ['DefaultCollection', 'Archive'] })));
    const { user } = renderApp('/environments');

    await screen.findByRole('region', { name: 'Environments by name' });
    await user.click(screen.getByRole('button', { name: 'Last 90 days' }));
    await user.click(screen.getByRole('button', { name: 'Classic release' }));
    await user.selectOptions(screen.getByLabelText('Collection'), 'Archive');
    await user.selectOptions(screen.getByLabelText('Project'), 'Payments');
    await user.selectOptions(screen.getByLabelText('Environment'), 'Production');

    await waitFor(() => {
      const last = requests.at(-1);
      expect([
        last?.get('window'),
        last?.get('kind'),
        last?.get('collection'),
        last?.get('project'),
        last?.get('environment'),
      ]).toEqual(['90d', 'release', 'Archive', 'Payments', 'Production']);
    });
    expect(screen.getByRole('button', { name: 'Last 90 days' })).toHaveAttribute('aria-pressed', 'true');
    expect(screen.getByRole('button', { name: 'Classic release' })).toHaveAttribute('aria-pressed', 'true');
  });

  it('offers no collection choice when the connection has one collection', async () => {
    serve();
    renderApp('/environments');

    await screen.findByRole('region', { name: 'Environments by name' });
    expect(screen.queryByLabelText('Collection')).toBeNull();
  });

  it('shows each project flow, stage by stage in order, and says when the order comes from names', async () => {
    serve();
    renderApp('/environments');

    const section = await screen.findByRole('region', { name: 'Pipeline flow' });
    const flows = within(section).getAllByRole('list');
    expect(flows).toHaveLength(3);
    const classic = within(section).getByRole('list', { name: 'Payments · Payments Release' });
    expect(
      within(classic)
        .getAllByRole('listitem')
        .map((stage) => stage.textContent),
    ).toEqual(['Dev4095% · 30 min ago', 'Production1275% · 3 h ago']);
    expect(within(section).getByRole('list', { name: 'Payments · YAML environments' })).toBeInTheDocument();
    expect(within(section).getByText(/YAML environments have no order in Azure DevOps/)).toBeInTheDocument();
    expect(
      within(within(section).getByRole('list', { name: 'Billing · YAML environments' })).getByRole(
        'listitem',
      ),
    ).toHaveTextContent('Sandbox0no deployments');
  });

  it('warns when the data is stale and still shows it', async () => {
    serve(environments({ freshness: [fresh('late', minutesAgo(40))] }));
    renderApp('/environments');

    expect(await screen.findByText('Data as of 40 min ago. Collection is late.')).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'Environments by name' })).toBeInTheDocument();
  });

  it('has no serious accessibility violations with data', async () => {
    serve();
    renderApp('/environments');
    await screen.findByRole('table', { name: 'Every environment' });

    const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
    expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
  });
});
