import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import type { CollectionFreshness } from '@/features/ops/api';
import { minutesAgo, problem, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

import type { EnvironmentSummary, EnvironmentTiers, EnvironmentsResponse } from './api';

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
        tier: 'Development',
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
        tier: 'Production',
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
        tier: 'Other',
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
    tiers: [
      { tier: 'Development', environments: 1, deployments: 40, successRate: 0.95, weekly: [18, 22] },
      { tier: 'Production', environments: 1, deployments: 12, successRate: 0.75, weekly: [5, 7] },
      { tier: 'Other', environments: 1, deployments: 0, successRate: null, weekly: [0, 0] },
    ],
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

const tierList: EnvironmentTiers = {
  connectionId,
  version: '22222222-2222-4222-8222-222222222222',
  tiers: ['Development', 'Test', 'Staging', 'Production', 'Other'],
  names: [
    { name: 'Dev', tier: 'Development', defaultTier: 'Development', set: false, environments: 1 },
    { name: 'Edge', tier: 'Production', defaultTier: 'Other', set: true, environments: 2 },
    { name: 'Production', tier: 'Production', defaultTier: 'Production', set: false, environments: 1 },
    { name: 'Sandbox', tier: 'Other', defaultTier: 'Other', set: false, environments: 1 },
  ],
};

function serve(body: EnvironmentsResponse = withFlows(environments())) {
  const requests: URLSearchParams[] = [];
  const saves: unknown[] = [];
  server.use(
    http.get('*/api/admin/environments/tiers', () => HttpResponse.json(tierList)),
    http.put('*/api/admin/environments/tiers', async ({ request }) => {
      saves.push(await request.json());
      return HttpResponse.json(tierList);
    }),
    http.get('*/api/connections', () =>
      HttpResponse.json([
        { id: connectionId, name: 'Prod ADO', collections: ['DefaultCollection', 'Archive'] },
      ]),
    ),
    http.get('*/api/insights/environments', ({ request }) => {
      requests.push(new URL(request.url).searchParams);
      return HttpResponse.json(body);
    }),
  );
  return Object.assign(requests, { saves });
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

    expect(await screen.findByRole('region', { name: 'Environments by tier' })).toBeInTheDocument();
  });

  it('says when deployments have not been collected yet', async () => {
    serve(
      environments({ freshness: [fresh('never', null)], environments: [], names: [], environmentNames: [] }),
    );
    renderApp('/environments');

    expect(await within(screen.getByRole('main')).findByText('Not collected yet')).toBeInTheDocument();
  });

  it('explains that there are no environments when the collector found none', async () => {
    serve(
      environments({ freshness: [fresh('ok', null)], environments: [], names: [], environmentNames: [] }),
    );
    renderApp('/environments');

    expect(await screen.findByText('No environments found')).toBeInTheDocument();
    expect(screen.getByText(/YAML pipelines that deploy to Azure DevOps environments/)).toBeInTheDocument();
  });

  it('shows a tile per tier by default, and per environment name on request, each with its deployments and success rate', async () => {
    serve();
    const { user } = renderApp('/environments');

    const byTier = await screen.findByRole('region', { name: 'Environments by tier' });
    expect(within(byTier).getByRole('group', { name: 'Development' })).toHaveTextContent(
      'Development4095% successful · 1 environment',
    );
    expect(screen.getByRole('button', { name: 'By tier' })).toHaveAttribute('aria-pressed', 'true');
    await user.click(screen.getByRole('button', { name: 'By name' }));

    const names = await screen.findByRole('region', { name: 'Environments by name' });
    expect(screen.getByRole('button', { name: 'By name' })).toHaveAttribute('aria-pressed', 'true');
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

  it('draws weekly deployments per tier, and as a table on request', async () => {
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
    ).toEqual(['Week of', 'Development', 'Production', 'Other']);
    expect(
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => row.textContent),
    ).toEqual(['2026-11-091850', '2026-11-162270']);
  });

  it('sorts its weeks by a column, kept in the address (F-080)', async () => {
    serve(
      withFlows(
        environments({
          tiers: [
            { tier: 'Development', environments: 1, deployments: 40, successRate: 0.95, weekly: [22, 18] },
            { tier: 'Production', environments: 1, deployments: 12, successRate: 0.75, weekly: [5, 7] },
            { tier: 'Other', environments: 1, deployments: 0, successRate: null, weekly: [0, 0] },
          ],
        }),
      ),
    );
    const { user, router } = renderApp('/environments');

    const card = await screen.findByRole('region', { name: 'Deployments per week' });
    await user.click(within(card).getByRole('button', { name: 'Show as table' }));
    const table = within(card).getByRole('table');
    const weeks = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getByRole('rowheader').textContent);
    expect(weeks()).toEqual(['2026-11-09', '2026-11-16']);

    await user.click(within(table).getByRole('button', { name: 'Development' }));

    expect(weeks()).toEqual(['2026-11-16', '2026-11-09']);
    expect(router.state.location.search).toContain('sort.weeks=Development%3Aasc');
  });

  it('sorts its environments by a column, kept in the address (F-080)', async () => {
    serve();
    const { user, router } = renderApp('/environments');

    const table = await screen.findByRole('table', { name: 'Every environment' });
    const projects = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getAllByRole('cell')[0]?.textContent);
    expect(projects()).toEqual(['Payments', 'Payments', 'Billing']);

    await user.click(within(table).getByRole('button', { name: 'Project' }));

    expect(projects()).toEqual(['Billing', 'Payments', 'Payments']);
    expect(router.state.location.search).toContain('sort.environments=project%3Aasc');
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

    await screen.findByRole('region', { name: 'Environments by tier' });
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
    server.use(
      http.get('*/api/connections', () =>
        HttpResponse.json([{ id: connectionId, name: 'Prod ADO', collections: ['DefaultCollection'] }]),
      ),
    );
    renderApp('/environments');

    await screen.findByRole('region', { name: 'Environments by tier' });
    expect(screen.queryByLabelText('Collection')).toBeNull();
  });

  it('shows each project flow, stage by stage in order, and says when the order comes from names', async () => {
    serve();
    const { user } = renderApp('/environments');

    const section = await screen.findByRole('region', { name: 'Pipeline flow' });
    await user.click(within(section).getByRole('button', { name: 'Pipeline flow' }));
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

  it('filters by tier and keeps it in the address', async () => {
    const requests = serve();
    const { user } = renderApp('/environments');

    await screen.findByRole('region', { name: 'Environments by tier' });
    await user.selectOptions(screen.getByLabelText('Tier'), 'Production');

    await waitFor(() => {
      expect(requests.at(-1)?.get('tier')).toBe('Production');
    });
    expect(screen.getByLabelText('Tier')).toHaveValue('Production');
  });

  it('starts the pipeline flow collapsed, below the weekly chart, and opens and closes it', async () => {
    serve();
    const { user } = renderApp('/environments');

    const section = await screen.findByRole('region', { name: 'Pipeline flow' });
    const weekly = screen.getByRole('region', { name: 'Deployments per week' });
    const toggle = within(section).getByRole('button', { name: 'Pipeline flow' });
    expect(weekly.compareDocumentPosition(section) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(toggle).toHaveAttribute('aria-expanded', 'false');
    expect(within(section).getByText('3 flows')).toBeInTheDocument();
    expect(within(section).queryByRole('list')).toBeNull();

    await user.click(toggle);
    expect(toggle).toHaveAttribute('aria-expanded', 'true');
    expect(within(section).getAllByRole('list')).toHaveLength(3);

    await user.click(toggle);
    expect(within(section).queryByRole('list')).toBeNull();
  });

  it('says the flow places YAML environments by their tier', async () => {
    serve();
    const { user } = renderApp('/environments');

    await user.click(
      within(await screen.findByRole('region', { name: 'Pipeline flow' })).getByRole('button', {
        name: 'Pipeline flow',
      }),
    );
    expect(
      await screen.findByText(
        /placed by their tier \(Development, Test, Staging, Production, Other\), then by name/,
      ),
    ).toBeInTheDocument();
  });

  it('lets Admins set the tier of an environment name and saves only the changes from the default', async () => {
    const requests = serve();
    const { user } = renderApp('/environments');

    const section = await screen.findByRole('region', { name: 'Environment tiers' });
    expect(await within(section).findByText('2 environments · set (default Other)')).toBeInTheDocument();
    await user.selectOptions(within(section).getByLabelText('Tier of Sandbox'), 'Development');
    expect(
      within(section).getByText('1 environment · set (default Other)', { exact: false }),
    ).toBeInTheDocument();
    await user.click(within(section).getByRole('button', { name: 'Save' }));

    await waitFor(() => {
      expect(requests.saves).toEqual([
        {
          version: tierList.version,
          names: [
            { name: 'Edge', tier: 'Production' },
            { name: 'Sandbox', tier: 'Development' },
          ],
        },
      ]);
    });
    expect(await within(section).findByText('Saved.')).toBeInTheDocument();
  });

  it('finds environment names in the tier list', async () => {
    serve();
    const { user } = renderApp('/environments');

    const section = await screen.findByRole('region', { name: 'Environment tiers' });
    await user.type(await within(section).findByLabelText('Find an environment name'), 'sand');

    expect(
      within(section)
        .getAllByRole('combobox')
        .map((select) => select.getAttribute('aria-label')),
    ).toEqual(['Tier of Sandbox']);
  });

  it('says when another Admin changed the tiers first', async () => {
    serve();
    server.use(http.put('*/api/admin/environments/tiers', () => problem(409, 'Changed by someone else')));
    const { user } = renderApp('/environments');

    const section = await screen.findByRole('region', { name: 'Environment tiers' });
    await user.click(await within(section).findByRole('button', { name: 'Save' }));

    expect(await within(section).findByRole('alert')).toHaveTextContent('changed by someone else');
  });

  it('shows Viewers the tiers but not the tier list', async () => {
    serve();
    server.use(http.get('*/api/me', () => HttpResponse.json(viewerUser)));
    renderApp('/environments');

    expect(await screen.findByRole('region', { name: 'Environments by tier' })).toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Environment tiers' })).toBeNull();
  });

  it('warns when the data is stale and still shows it', async () => {
    serve(environments({ freshness: [fresh('late', minutesAgo(40))] }));
    renderApp('/environments');

    expect(await screen.findByText('Data as of 40 min ago. Collection is late.')).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'Environments by tier' })).toBeInTheDocument();
  });

  it('has no serious accessibility violations with data', async () => {
    serve();
    renderApp('/environments');
    await screen.findByRole('table', { name: 'Every environment' });

    const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
    expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
  });
});
