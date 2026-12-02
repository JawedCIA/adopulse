import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import type { CollectionFreshness } from '@/features/ops/api';
import { writeThemePreference, type ThemePreference } from '@/lib/preferences';
import { minutesAgo, problem, server } from '@/test/msw';
import { renderApp } from '@/test/render-app';
import { visibleText } from '@/test/visible-text';
import { overviewHelp } from '@/features/help/help-text';

import type { OverviewResponse, TimelinePoint, TimelineResponse } from './api';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';

function fresh(
  collectorState: CollectionFreshness['collectorState'] = 'ok',
  asOf: string | null = minutesAgo(1),
): CollectionFreshness {
  return { collection: 'DefaultCollection', asOf, collectorState };
}

function overview(overrides: Partial<OverviewResponse> = {}): OverviewResponse {
  return {
    connectionId,
    freshness: [fresh()],
    queue: { status: 'ready', asOf: minutesAgo(2), queued: 12, p95WaitSeconds: 420 },
    agents: { status: 'ready', asOf: minutesAgo(1), online: 10, busy: 8, idle: 2, offline: 1 },
    running: { status: 'ready', asOf: minutesAgo(3), running: 5 },
    results: {
      status: 'ready',
      asOf: minutesAgo(3),
      succeededLastHour: 40,
      failedLastHour: 2,
      finished24h: 200,
      failed24h: 10,
      successRate24h: 0.95,
    },
    checks: [
      {
        id: 'idleAgents',
        label: 'Every pool has an idle online agent',
        status: 'warning',
        value: '1 of 2 pools has an idle agent',
        reason: 'Windows: 0 of 4 agents idle',
      },
      {
        id: 'waitP95',
        label: 'p95 wait in the last hour under 5 minutes',
        status: 'warning',
        value: 'p95 wait 7.0 min',
        reason: 'p95 wait 7.0 min, over 5 min',
      },
      {
        id: 'failedRuns',
        label: 'No failed runs in the last hour',
        status: 'warning',
        value: '2 failed runs in the last hour',
        reason: '2 failed runs in the last hour',
      },
      {
        id: 'collector',
        label: 'Every collector job ok',
        status: 'ok',
        value: '10 of 10 collector jobs ok',
        reason: null,
      },
    ],
    platform: { status: 'up', asOf: minutesAgo(1) },
    productionDeployments: { value: 14, asOf: minutesAgo(5) },
    changeFailureRate: { setUp: true, rate: 0.125, asOf: minutesAgo(3) },
    openPullRequests: { value: 23, asOf: minutesAgo(4) },
    ...overrides,
  };
}

/** An hour a minute at a time: the first quarter-hour quieter than the last. */
function timeline(
  change: (point: TimelinePoint, index: number) => Partial<TimelinePoint> = () => ({}),
): TimelineResponse {
  const start = Date.now() - 59 * 60_000;
  return {
    connectionId,
    minutes: 60,
    asOf: minutesAgo(1),
    points: Array.from({ length: 60 }, (_, index) => {
      const early = index < 15;
      const point: TimelinePoint = {
        minute: new Date(start + index * 60_000).toISOString(),
        queued: early ? 1 : 3,
        busy: early ? 4 : 8,
        idle: early ? 6 : 2,
        offline: 1,
        running: early ? 4 : 8,
        succeeded: early ? 9 : 10,
        failed: early ? 1 : 0,
        p95WaitSeconds: early ? 120 : 60,
      };
      return { ...point, ...change(point, index) };
    }),
  };
}

function serve(body: OverviewResponse = overview(), live: TimelineResponse = timeline()) {
  server.use(
    http.get('*/api/ops/overview/timeline', () => HttpResponse.json(live)),
    http.get('*/api/connections', () => HttpResponse.json([{ id: connectionId, name: 'Prod ADO' }])),
    http.get('*/api/ops/overview', () => HttpResponse.json(body)),
  );
}

function tile(label: string) {
  return within(screen.getByRole('region', { name: 'Key figures' })).getByRole('group', { name: label });
}

describe('overview page', () => {
  it('asks Admins to add a connection when there is none', async () => {
    renderApp('/');

    expect(await screen.findByText('No Azure DevOps connection yet')).toBeInTheDocument();
  });

  it('shows a loading state while the overview loads', async () => {
    serve();
    server.use(
      http.get('*/api/ops/overview', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    renderApp('/');

    expect(await screen.findByRole('status', { name: 'Loading the overview' })).toBeInTheDocument();
  });

  it('offers a retry when the overview fails to load', async () => {
    let calls = 0;
    serve();
    server.use(
      http.get('*/api/ops/overview', () => {
        calls += 1;
        return calls === 1 ? problem(500, 'Server error') : HttpResponse.json(overview());
      }),
    );
    const { user } = renderApp('/');

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('The overview could not be loaded.');
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('region', { name: 'Platform flow' })).toBeInTheDocument();
  });

  it('says when nothing has been collected yet', async () => {
    const empty = { status: 'notCollected' as const, asOf: null };
    serve(
      overview({
        queue: { ...empty, queued: 0, p95WaitSeconds: null },
        agents: { ...empty, online: 0, busy: 0, idle: 0, offline: 0 },
        running: { ...empty, running: 0 },
        results: {
          ...empty,
          succeededLastHour: 0,
          failedLastHour: 0,
          finished24h: 0,
          failed24h: 0,
          successRate24h: null,
        },
      }),
    );
    renderApp('/');

    // Within the page: the header's status (F-034) can say the same words.
    expect(await within(screen.getByRole('main')).findByText('Not collected yet')).toBeInTheDocument();
  });

  it('shows the four key figures with their times', async () => {
    serve();
    renderApp('/');

    await screen.findByRole('region', { name: 'Key figures' });
    expect(tile('Success rate (24 h)')).toHaveTextContent('95%200 finished runs · as of 3 min ago');
    expect(tile('p95 wait (1 h)')).toHaveTextContent('7 minas of 2 min ago');
    expect(tile('Agent usage')).toHaveTextContent('80%8 busy of 10 online · as of 1 min ago');
    expect(tile('Failed runs (24 h)')).toHaveTextContent('10as of 3 min ago');
  });

  it('shows the agent and queue figures as the API counts them, each pool once, for a two-collection connection (F-081)', async () => {
    const requests: URL[] = [];
    serve(
      overview({
        freshness: [
          { collection: 'DefaultCollection', asOf: minutesAgo(1), collectorState: 'ok' },
          { collection: 'Archive', asOf: minutesAgo(1), collectorState: 'ok' },
        ],
      }),
    );
    server.use(
      http.get('*/api/connections', () =>
        HttpResponse.json([
          { id: connectionId, name: 'Prod ADO', collections: ['DefaultCollection', 'Archive'] },
        ]),
      ),
      http.get('*/api/ops/overview', ({ request }) => {
        requests.push(new URL(request.url));
        return HttpResponse.json(
          overview({
            freshness: [
              { collection: 'DefaultCollection', asOf: minutesAgo(1), collectorState: 'ok' },
              { collection: 'Archive', asOf: minutesAgo(1), collectorState: 'ok' },
            ],
          }),
        );
      }),
    );
    renderApp('/');

    const flow = await screen.findByRole('group', { name: /^Platform flow\./ });
    expect(flow).toHaveAccessibleName(
      'Platform flow. Queue: 12 queued, Agents: 8 busy, Running: 5 running, Results: 40 succeeded.',
    );
    expect(tile('Agent usage')).toHaveTextContent('80%8 busy of 10 online');
    expect(requests.length).toBeGreaterThan(0);
    expect(requests.every((url) => !url.searchParams.has('collection'))).toBe(true);
  });

  it('draws the flow as linked stages with their health, in words', async () => {
    serve();
    renderApp('/');

    const flow = await screen.findByRole('group', { name: /^Platform flow\./ });
    expect(flow).toHaveAccessibleName(
      'Platform flow. Queue: 12 queued, Agents: 8 busy, Running: 5 running, Results: 40 succeeded.',
    );
    expect(within(flow).getByRole('link', { name: /^Queue/ })).toHaveAttribute('href', '/queue');
    expect(within(flow).getByRole('link', { name: /^Agents/ })).toHaveTextContent('Needs attention');
    expect(within(flow).getByRole('link', { name: /^Running/ })).toHaveAttribute('href', '/pipelines');
    expect(within(flow).getByRole('link', { name: /^Results/ })).toHaveAttribute('href', '/failures');
  });

  it('moves more dots along a link the busier it is, and none when idle', async () => {
    serve(overview({ queue: { status: 'ready', asOf: minutesAgo(2), queued: 0, p95WaitSeconds: 30 } }));
    const { container } = renderApp('/');

    await screen.findByRole('group', { name: /^Platform flow\./ });
    // Queue → Agents idle; Agents → Running 8 busy; Running → Results 42 finished.
    expect(
      [...container.querySelectorAll('svg[data-dots]')].map((svg) => svg.getAttribute('data-dots')),
    ).toEqual(['0', '2', '4']);
    expect(container.querySelectorAll('circle.app-flow-dot')).toHaveLength(6);
  });

  it('shows every stage as a list on request', async () => {
    serve();
    const { user } = renderApp('/');

    await user.click(await screen.findByRole('button', { name: 'Show as list' }));

    expect(
      within(screen.getByRole('list', { name: 'Platform flow stages' }))
        .getAllByRole('listitem')
        .map((item) => visibleText(item)),
    ).toEqual([
      'Queue12 queued · p95 wait 7 minUpdated 2 min ago',
      'Agents8 busy · 2 idle · 1 offlineUpdated 1 min ago',
      'Running5 running · pipeline runs in progressUpdated 3 min ago',
      'Results40 succeeded · 2 failed in the last hourUpdated 3 min ago',
    ]);
  });

  it('shows each stage’s update time, ticking, and warns on the stages whose collector job is late or failing (F-034)', async () => {
    serve();
    const row = (job: string, state: string) => ({
      profileId: connectionId,
      profileName: 'Prod ADO',
      // Agents and queue run once for the whole connection (F-081).
      collection: job === 'agents' || job === 'queue' ? null : 'DefaultCollection',
      job,
      intervalSeconds: 30,
      lastStartedAt: null,
      lastFinishedAt: null,
      lastSuccessAt: null,
      lastOutcome: null,
      lastError: null,
      itemCount: null,
      lagSeconds: null,
      state,
      overlapSkips: 0,
    });
    server.use(
      http.get('*/api/collector/status', () =>
        HttpResponse.json([
          row('queue', 'late'),
          row('agents', 'ok'),
          row('builds', 'failing'),
          // Another connection's failing queue changes nothing here.
          { ...row('agents', 'failing'), profileId: 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb' },
        ]),
      ),
    );
    const { user } = renderApp('/');

    const flow = await screen.findByRole('group', { name: /^Platform flow\./ });
    await waitFor(() => {
      expect(flow.querySelectorAll('[data-freshness="failing"]')).toHaveLength(2);
    });
    await user.click(screen.getByRole('button', { name: 'Show as list' }));
    const states = within(screen.getByRole('list', { name: 'Platform flow stages' }))
      .getAllByRole('listitem')
      .map((item) => item.querySelector('[data-freshness]')?.textContent);
    expect(states).toEqual([
      'Updated 2 min ago · collection is late',
      'Updated 1 min ago',
      'Updated 3 min ago · collection is failing',
      'Updated 3 min ago · collection is failing',
    ]);
  });

  it('explains every key figure, chart, health check, flow stage, and System layer chip with a help tip (F-071)', async () => {
    serve();
    renderApp('/');
    await screen.findByRole('group', { name: /^Platform flow\./ });
    await screen.findByRole('link', { name: /Change failure rate/ });

    const tips = screen
      .getAllByRole('button', { name: /^About / })
      .map((button) => [button.getAttribute('aria-label'), button])
      .filter((entry): entry is [string, HTMLElement] => entry[0] !== null);
    const named = new Map(tips);
    const expected = [...Object.values(overviewHelp)];
    for (const entry of expected) {
      const button = named.get(`About ${entry.name}`);
      expect(button, entry.name).toBeDefined();
      expect(button).toHaveAccessibleDescription(entry.text);
    }
    // Each tip is beside its link, never inside one.
    for (const [, button] of tips) {
      expect(button.closest('a')).toBeNull();
    }
  });

  it('lists the health checks with an icon and words, and why when one is not ok', async () => {
    serve();
    renderApp('/');

    const checks = await screen.findByRole('region', { name: 'Health checks' });
    const items = within(checks).getAllByRole('listitem');
    expect(visibleText(items[0])).toBe(
      'Every pool has an idle online agent⚠ warning · 1 of 2 pools has an idle agentWindows: 0 of 4 agents idle',
    );
    expect(visibleText(items[3])).toBe('Every collector job ok✓ ok · 10 of 10 collector jobs ok');
  });

  it('shows the System layer chips, leaving out the change failure rate until deployments are set up', async () => {
    serve();
    const { unmount } = renderApp('/');

    const layer = await screen.findByRole('region', { name: 'System layer' });
    expect(within(layer).getByRole('link', { name: /Platform/ })).toHaveAttribute('href', '/platform');
    expect(within(layer).getByRole('link', { name: /Production deployments/ })).toHaveTextContent('14');
    expect(within(layer).getByRole('link', { name: /Change failure rate/ })).toHaveTextContent('12.5%');
    expect(within(layer).getByRole('link', { name: /Open pull requests/ })).toHaveTextContent('23');
    unmount();

    serve(
      overview({
        changeFailureRate: { setUp: false, rate: null, asOf: null },
        openPullRequests: { value: null, asOf: null },
        platform: { status: 'unknown', asOf: null },
      }),
    );
    renderApp('/');
    const later = await screen.findByRole('region', { name: 'System layer' });
    expect(within(later).queryByRole('link', { name: /Change failure rate/ })).toBeNull();
    expect(within(later).getByRole('link', { name: /Open pull requests/ })).toHaveTextContent(
      'Not collected yet',
    );
    expect(within(later).getByRole('link', { name: /Platform/ })).toHaveTextContent('Not collected yet');
  });

  it('says which stages are not collected yet or not available for the account', async () => {
    serve(
      overview({
        running: { status: 'notAvailable', asOf: null, running: 0 },
        results: {
          status: 'notCollected',
          asOf: null,
          succeededLastHour: 0,
          failedLastHour: 0,
          finished24h: 0,
          failed24h: 0,
          successRate24h: null,
        },
      }),
    );
    renderApp('/');

    const flow = await screen.findByRole('group', { name: /^Platform flow\./ });
    expect(within(flow).getByRole('link', { name: /^Running/ })).toHaveTextContent(
      'Not available for this account',
    );
    expect(within(flow).getByRole('link', { name: /^Results/ })).toHaveTextContent('Not collected yet');
  });

  it('draws the last hour live: activity and results per minute, each labelled in words', async () => {
    serve();
    renderApp('/');

    const live = await screen.findByRole('region', { name: 'Live' });
    expect(within(live).getByText(/^as of 1 min ago/)).toBeInTheDocument();
    expect(
      await within(live).findByRole('img', {
        name: /^Activity over the last hour\. At \d\d:\d\d: 3 queued, 8 busy, 2 idle, 1 offline agents, 8 running\.$/,
      }),
    ).toBeInTheDocument();
    expect(
      within(live).getByRole('img', {
        name: 'Runs finished per minute over the last hour: 585 succeeded, 15 failed.',
      }),
    ).toBeInTheDocument();
  });

  it('shows each live chart as a table on request, newest minute first', async () => {
    serve(
      overview(),
      timeline((_, index) => (index === 59 ? { queued: 7 } : {})),
    );
    const { user } = renderApp('/');

    const card = await screen.findByRole('region', { name: 'Activity' });
    await user.click(within(card).getByRole('button', { name: 'Show as table' }));

    const rows = within(within(card).getByRole('table')).getAllByRole('row');
    expect(rows).toHaveLength(61);
    expect(rows[1]?.textContent).toMatch(/^\d\d:\d\d782181\.0$/);
  });

  it('sorts its activity per minute by a column, kept in the address (F-080)', async () => {
    serve(
      overview(),
      timeline((_, index) => (index === 30 ? { queued: 0 } : {})),
    );
    const { user, router } = renderApp('/');

    const card = await screen.findByRole('region', { name: 'Activity' });
    await user.click(within(card).getByRole('button', { name: 'Show as table' }));
    const table = within(card).getByRole('table');
    const firstQueued = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getAllByRole('cell')[0]?.textContent)[0];
    expect(firstQueued()).toBe('3');

    await user.click(within(table).getByRole('button', { name: 'Queued' }));

    expect(firstQueued()).toBe('0');
    expect(router.state.location.search).toContain('sort.activity=queued%3Aasc');
  });

  it('sorts its results per minute by a column, kept in the address (F-080)', async () => {
    serve(
      overview(),
      timeline((_, index) => (index === 30 ? { succeeded: 0 } : {})),
    );
    const { user, router } = renderApp('/');

    const card = await screen.findByRole('region', { name: 'Results per minute' });
    await user.click(within(card).getByRole('button', { name: 'Show as table' }));
    const table = within(card).getByRole('table');
    const firstSucceeded = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getAllByRole('cell')[0]?.textContent)[0];
    expect(firstSucceeded()).toBe('10');

    await user.click(within(table).getByRole('button', { name: 'Succeeded' }));

    expect(firstSucceeded()).toBe('0');
    expect(router.state.location.search).toContain('sort.results=succeeded%3Aasc');
  });

  it('says when the live charts have nothing yet, or a series has no data this hour', async () => {
    const nothing = timeline(() => ({
      queued: null,
      busy: null,
      idle: null,
      offline: null,
      running: null,
      succeeded: null,
      failed: null,
      p95WaitSeconds: null,
    }));
    serve(overview(), { ...nothing, asOf: null });
    const { unmount } = renderApp('/');

    expect(await screen.findByText(/^Not collected yet\. The charts fill in/)).toBeInTheDocument();
    unmount();

    serve(
      overview(),
      timeline(() => ({ running: null })),
    );
    renderApp('/');
    expect(await screen.findByText('No data this hour for: Running.')).toBeInTheDocument();
  });

  it('offers a retry when the live charts fail to load, and still shows the rest', async () => {
    let calls = 0;
    serve();
    server.use(
      http.get('*/api/ops/overview/timeline', () => {
        calls += 1;
        return calls === 1 ? problem(500, 'Server error') : HttpResponse.json(timeline());
      }),
    );
    const { user } = renderApp('/');

    const live = await screen.findByRole('region', { name: 'Live' });
    const alert = await within(live).findByRole('alert');
    expect(alert).toHaveTextContent('The live charts could not be loaded.');
    expect(screen.getByRole('region', { name: 'Key figures' })).toBeInTheDocument();
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));

    expect(await within(live).findByRole('region', { name: 'Activity' })).toBeInTheDocument();
  });

  it('gives each key figure its last hour and the change since an hour ago in words', async () => {
    serve();
    renderApp('/');

    await screen.findByRole('region', { name: 'Key figures' });
    expect(
      await within(tile('Success rate (24 h)')).findByText('up from 90% an hour ago'),
    ).toBeInTheDocument();
    expect(within(tile('p95 wait (1 h)')).getByText('down from 2 min an hour ago')).toBeInTheDocument();
    expect(within(tile('Agent usage')).getByText('up from 40% an hour ago')).toBeInTheDocument();
    expect(
      within(tile('Failed runs (24 h)')).getByText('down from 1 a minute an hour ago'),
    ).toBeInTheDocument();
    expect(
      within(tile('Agent usage')).getByRole('img', { name: 'Agent usage over the last hour' }),
    ).toBeInTheDocument();
  });

  it('shows a tile sparkline as soon as there is data, and the change only after an hour', async () => {
    serve(
      overview(),
      timeline((_, index) => (index < 50 ? { succeeded: null, failed: null } : {})),
    );
    renderApp('/');

    await screen.findByRole('region', { name: 'Key figures' });
    expect(
      await within(tile('Success rate (24 h)')).findByRole('img', {
        name: 'Success rate over the last hour',
      }),
    ).toBeInTheDocument();
    expect(
      within(tile('Success rate (24 h)')).getByText('change shown after an hour of data'),
    ).toBeInTheDocument();
  });

  it('warns when the data is stale and still shows it', async () => {
    serve(overview({ freshness: [fresh('late', minutesAgo(40))] }));
    renderApp('/');

    expect(await screen.findByText('Data as of 40 min ago. Collection is late.')).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'Platform flow' })).toBeInTheDocument();
  });

  it.each<ThemePreference>(['light', 'dark'])(
    'has no serious accessibility violations with data in the %s theme',
    async (theme) => {
      writeThemePreference(theme);
      serve();
      renderApp('/');
      expect(document.documentElement).toHaveAttribute('data-theme', theme);
      await screen.findByRole('region', { name: 'System layer' });

      const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
      expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
    },
  );
});
