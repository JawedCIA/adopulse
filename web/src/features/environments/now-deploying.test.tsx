import { screen, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import type { CollectionFreshness } from '@/features/ops/api';
import { writeThemePreference, type ThemePreference } from '@/lib/preferences';
import { minutesAgo, problem, server } from '@/test/msw';
import { renderApp } from '@/test/render-app';

import type { ActiveDeployment, ActiveDeploymentsResponse } from './api';

// F-088 criterion 4: the "Now deploying" panel on the Environments page.

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';

function fresh(
  collectorState: CollectionFreshness['collectorState'] = 'ok',
  asOf: string | null = minutesAgo(0),
  collection = 'DefaultCollection',
): CollectionFreshness {
  return { collection, asOf, collectorState };
}

function deployment(overrides: Partial<ActiveDeployment> = {}): ActiveDeployment {
  return {
    collection: 'DefaultCollection',
    project: 'Payments',
    kind: 'yaml',
    environment: 'Production',
    pipeline: 'Payments deploy',
    releaseName: null,
    state: 'inProgress',
    operationStatus: null,
    queueTime: minutesAgo(6),
    startTime: minutesAgo(5),
    capturedAt: minutesAgo(0),
    ...overrides,
  };
}

function active(overrides: Partial<ActiveDeploymentsResponse> = {}): ActiveDeploymentsResponse {
  return {
    connectionId,
    freshness: [fresh()],
    projectsRead: 2,
    inProgress: 1,
    waiting: 1,
    deployments: [
      deployment(),
      deployment({
        project: 'Billing',
        kind: 'release',
        environment: 'Test',
        pipeline: 'Billing Release',
        releaseName: 'Release-30',
        state: 'waiting',
        operationStatus: 'queuedForAgent',
        queueTime: minutesAgo(9),
        startTime: null,
      }),
    ],
    ...overrides,
  };
}

/** Serves the connection, keeps the history loading, and answers the panel with the body or the function. */
function serve(body: ActiveDeploymentsResponse | (() => Response) = active()) {
  const requests: URLSearchParams[] = [];
  server.use(
    http.get('*/api/connections', () =>
      HttpResponse.json([
        { id: connectionId, name: 'Prod ADO', collections: ['DefaultCollection', 'Archive'] },
      ]),
    ),
    http.get('*/api/insights/environments', async () => {
      await delay('infinite');
      return HttpResponse.json({});
    }),
    http.get('*/api/ops/deployments/active', ({ request }) => {
      requests.push(new URL(request.url).searchParams);
      return typeof body === 'function' ? body() : HttpResponse.json(body);
    }),
  );
  return requests;
}

type User = ReturnType<typeof renderApp>['user'];

/** The panel, opened: it starts collapsed. */
async function panel(user: User) {
  const section = await screen.findByRole('region', { name: 'Now deploying' });
  const toggle = within(section).getByRole('button', { name: 'Now deploying' });
  if (toggle.getAttribute('aria-expanded') === 'false') {
    await user.click(toggle);
  }
  return section;
}

describe('now deploying panel', () => {
  it('starts collapsed with a summary in its header, and opens and closes', async () => {
    serve();
    const { user } = renderApp('/environments');

    const section = await screen.findByRole('region', { name: 'Now deploying' });
    const toggle = within(section).getByRole('button', { name: 'Now deploying' });
    expect(toggle).toHaveAttribute('aria-expanded', 'false');
    expect(await within(section).findByText('1 in progress · 1 waiting')).toBeInTheDocument();
    expect(within(section).queryByRole('listitem')).toBeNull();
    expect(toggle.querySelectorAll('svg')[1]).toHaveClass('motion-safe:animate-spin');

    await user.click(toggle);
    expect(toggle).toHaveAttribute('aria-expanded', 'true');
    expect(await within(section).findAllByRole('listitem')).toHaveLength(2);

    await user.click(toggle);
    expect(toggle).toHaveAttribute('aria-expanded', 'false');
    expect(within(section).queryByRole('listitem')).toBeNull();
  });

  it.each<[string, Partial<ActiveDeploymentsResponse>]>([
    ['Not checked yet', { freshness: [fresh('never', null)], projectsRead: 0, deployments: [] }],
    ['Nothing to watch yet', { projectsRead: 0, deployments: [] }],
    ['Nothing deploying right now', { inProgress: 0, waiting: 0, deployments: [] }],
  ])('says “%s” in its header while collapsed', async (text, overrides) => {
    serve(active(overrides));
    renderApp('/environments');

    const section = await screen.findByRole('region', { name: 'Now deploying' });
    expect(await within(section).findByText(text)).toBeInTheDocument();
  });

  it('shows a loading state while the deployments in progress load', async () => {
    serve();
    server.use(
      http.get('*/api/ops/deployments/active', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    const { user } = renderApp('/environments');

    expect(
      await within(await panel(user)).findByRole('status', { name: 'Loading deployments in progress' }),
    ).toBeInTheDocument();
  });

  it('offers a retry when they fail to load', async () => {
    let calls = 0;
    serve(() => {
      calls += 1;
      return calls === 1 ? problem(500, 'Server error') : HttpResponse.json(active());
    });
    const { user } = renderApp('/environments');

    const alert = await within(await panel(user)).findByRole('alert');
    expect(alert).toHaveTextContent('Deployments in progress could not be loaded.');
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));

    expect(await within(await panel(user)).findByText('Payments deploy')).toBeInTheDocument();
  });

  it('says when the collector has not checked yet', async () => {
    serve(
      active({
        freshness: [fresh('never', null)],
        projectsRead: 0,
        inProgress: 0,
        waiting: 0,
        deployments: [],
      }),
    );
    const { user } = renderApp('/environments');

    expect(await within(await panel(user)).findByText(/after its first run/)).toBeInTheDocument();
  });

  it('does not say nothing is deploying before any project has been read', async () => {
    serve(active({ projectsRead: 0, inProgress: 0, waiting: 0, deployments: [] }));
    const { user } = renderApp('/environments');

    const section = await panel(user);
    expect(
      await within(section).findByText(/No environment or release pipeline to watch yet/),
    ).toBeInTheDocument();
    expect(within(section).queryByText('Nothing deploying right now.')).toBeNull();
  });

  it('says when nothing is deploying', async () => {
    serve(active({ inProgress: 0, waiting: 0, deployments: [] }));
    const { user } = renderApp('/environments');

    expect(await within(await panel(user)).findByText('Nothing deploying right now.')).toBeInTheDocument();
  });

  it('lists each deployment with its environment, pipeline, state, and how long it has run or waited', async () => {
    serve();
    const { user } = renderApp('/environments');

    const section = await panel(user);
    const items = await within(section).findAllByRole('listitem');
    expect(within(section).getByText('1 in progress · 1 waiting')).toBeInTheDocument();
    expect(items).toHaveLength(2);
    expect(items[0]).toHaveTextContent('Deploying');
    expect(items[0]).toHaveTextContent('Production');
    expect(items[0]).toHaveTextContent('Payments deploy');
    expect(items[0]).toHaveTextContent('for 5 min');
    expect(items[1]).toHaveTextContent('Queued for agent');
    expect(items[1]).toHaveTextContent('Billing Release (Release-30)');
    expect(items[1]).toHaveTextContent('waiting 9 min');
    expect(items[0]?.querySelector('svg')).toHaveClass('motion-safe:animate-spin');
    expect(items[1]?.querySelector('svg')).toHaveClass('motion-safe:animate-pulse');
  });

  it('names each row’s collection while it shows several', async () => {
    serve(
      active({
        freshness: [fresh(), fresh('ok', minutesAgo(0), 'Archive')],
        deployments: [deployment({ collection: 'Archive' })],
      }),
    );
    const { user } = renderApp('/environments');

    expect((await within(await panel(user)).findAllByRole('listitem'))[0]).toHaveTextContent(
      'Payments · Archive',
    );
  });

  it('asks for the collection chosen in the address', async () => {
    const requests = serve();
    const { user } = renderApp('/environments?collection=Archive');

    await within(await panel(user)).findAllByRole('listitem');
    expect(requests.map((request) => request.get('collection'))).toContain('Archive');
  });

  it('renders names as text, never as markup', async () => {
    serve(active({ deployments: [deployment({ pipeline: '<b>bold</b>', environment: '<i>env</i>' })] }));
    const { user } = renderApp('/environments');

    const section = await panel(user);
    expect(await within(section).findByText('<b>bold</b>')).toBeInTheDocument();
    expect(within(section).getByText('<i>env</i>')).toBeInTheDocument();
    expect(section.querySelector('b, i')).toBeNull();
  });

  it('warns when the data is stale and still shows it', async () => {
    serve(active({ freshness: [fresh('late', minutesAgo(40))] }));
    const { user } = renderApp('/environments');

    const section = await panel(user);
    expect(
      await within(section).findByText('Data as of 40 min ago. Collection is late.'),
    ).toBeInTheDocument();
    expect(within(section).getByText('Payments deploy')).toBeInTheDocument();
  });

  it.each<ThemePreference>(['light', 'dark'])(
    'has no serious accessibility violations with deployments in the %s theme',
    async (theme) => {
      writeThemePreference(theme);
      serve();
      const { user } = renderApp('/environments');
      await within(await panel(user)).findAllByRole('listitem');

      const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
      expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
    },
  );
});
