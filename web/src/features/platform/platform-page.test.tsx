import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import type { CollectionFreshness } from '@/features/ops/api';
import { minutesAgo, problem, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

import type { PlatformHealth } from './api';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';

function fresh(
  collectorState: CollectionFreshness['collectorState'] = 'ok',
  asOf: string | null = minutesAgo(0),
): CollectionFreshness {
  return { collection: 'DefaultCollection', asOf, collectorState };
}

const overall = {
  requests: 1200,
  errors: 6,
  errorRate: 0.005,
  throttled: 2,
  circuitOpen: 0,
  p50Ms: 120,
  p95Ms: 640,
  maxMs: 2300,
};

function response(overrides: Partial<PlatformHealth> = {}): PlatformHealth {
  return {
    connectionId,
    freshness: [fresh()],
    window: '24h',
    status: 'up',
    reasons: [],
    availability: 0.995,
    checks: 1440,
    failedChecks: 7,
    lastContact: minutesAgo(1),
    breaker: 'closed',
    overall,
    areas: [
      { area: 'build', ...overall, requests: 800, errors: 6, errorRate: 0.0075 },
      { area: 'wit', ...overall, requests: 400, errors: 0, errorRate: 0, throttled: 0, p95Ms: 300 },
    ],
    timeline: [
      { start: minutesAgo(10), requests: 0, errors: 0, p50Ms: null, p95Ms: null, availability: null },
      { start: minutesAgo(5), requests: 40, errors: 1, p50Ms: 110, p95Ms: 500, availability: 1 },
    ],
    stuckProjects: [
      {
        collection: 'DefaultCollection',
        name: 'Migration Sandbox',
        state: 'createPending',
        lastUpdateTime: minutesAgo(180),
      },
    ],
    probedAt: minutesAgo(60),
    probeAreas: [
      { area: 'core', status: 'available' },
      { area: 'analytics', status: 'notAvailable' },
    ],
    ...overrides,
  };
}

function platform(body: PlatformHealth | ((url: URL) => PlatformHealth) = response()) {
  const requests: URL[] = [];
  server.use(
    http.get('*/api/connections', () => HttpResponse.json([{ id: connectionId, name: 'Prod ADO' }])),
    http.get('*/api/platform/health', ({ request }) => {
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

describe('platform page', () => {
  it('asks Admins to add a connection when there is none', async () => {
    renderApp('/platform');

    expect(await screen.findByText('No Azure DevOps connection yet')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Add a connection in Settings' })).toHaveAttribute(
      'href',
      '/settings',
    );
  });

  it('tells other users to ask an administrator for a connection', async () => {
    server.use(http.get('*/api/me', () => HttpResponse.json(viewerUser)));
    renderApp('/platform');

    expect(
      await screen.findByText('Ask an administrator to add a connection to Azure DevOps.'),
    ).toBeInTheDocument();
  });

  it('shows a loading state while the health loads', async () => {
    platform();
    server.use(
      http.get('*/api/platform/health', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    renderApp('/platform');

    expect(await screen.findByRole('status', { name: 'Loading platform health' })).toBeInTheDocument();
  });

  it('offers a retry when the health fails to load, and never claims the server is up', async () => {
    let calls = 0;
    platform();
    server.use(
      http.get('*/api/platform/health', () => {
        calls += 1;
        return calls === 1 ? problem(500, 'Server error') : HttpResponse.json(response());
      }),
    );
    const { user } = renderApp('/platform');

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Platform health could not be loaded.');
    expect(screen.queryByText('Up')).toBeNull();
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('region', { name: 'Summary' })).toBeInTheDocument();
  });

  it('says when the server has not been checked yet', async () => {
    platform(
      response({
        freshness: [fresh('never', null)],
        status: 'unknown',
        availability: null,
        checks: 0,
        lastContact: null,
      }),
    );
    renderApp('/platform');

    expect(await screen.findByText('Not checked yet')).toBeInTheDocument();
  });

  it.each([
    ['up', 'Up', [] as string[]],
    ['degraded', 'Degraded', ['More than 5% of requests over the last 15 minutes failed.']],
    ['down', 'Down', ['The last 3 checks failed.']],
  ] as const)('shows the %s status as a word with an icon and its reasons', async (status, word, reasons) => {
    platform(response({ status, reasons: [...reasons] }));
    renderApp('/platform');

    const badge = await screen.findByRole('status', { name: `Server status: ${word}` });
    expect(badge).toHaveTextContent(word);
    expect(badge.querySelector('svg')).not.toBeNull();
    for (const reason of reasons) {
      expect(screen.getByText(reason)).toBeInTheDocument();
    }
  });

  it('summarizes availability, response time, errors, and throttling', async () => {
    platform();
    renderApp('/platform');

    await screen.findByRole('region', { name: 'Summary' });
    expect(tile('Availability')).toHaveTextContent('99.5%7 of 1,440 checks failed');
    expect(tile('Response time (p95)')).toHaveTextContent('640 msp50 120 ms · longest 2.3 s');
    expect(tile('Error rate')).toHaveTextContent('0.5%6 of 1,200 requests');
    expect(tile('Throttled')).toHaveTextContent('2requests asked to wait');
  });

  it('draws response time with a label, and as a table on request', async () => {
    platform();
    const { user } = renderApp('/platform');

    expect(
      await screen.findByRole('img', { name: 'Response time in the last 24 hours: p50 120 ms, p95 640 ms' }),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Show as table' }));

    const rows = within(screen.getByRole('table', { name: 'Response time per interval' }))
      .getAllByRole('row')
      .slice(1);
    expect(rows).toHaveLength(2);
    expect(rows[1]).toHaveTextContent('110 ms500 ms401100%');
  });

  it('lists each API area and the projects stuck being created or deleted', async () => {
    platform();
    renderApp('/platform');

    const areas = await screen.findByRole('table', { name: 'Requests per API area' });
    expect(
      within(areas)
        .getAllByRole('row')
        .slice(1)
        .map((row) => row.textContent),
    ).toEqual(['Builds8006 (0.8%)2120 ms640 ms2.3 s', 'Work items4000 (0%)0120 ms300 ms2.3 s']);
    const stuck = screen.getByRole('table', { name: 'Projects stuck being created or deleted' });
    expect(
      within(stuck)
        .getAllByRole('cell')
        .map((cell) => cell.textContent),
    ).toEqual(['Migration Sandbox', 'DefaultCollection', 'Queued for creation', '3 h ago']);
    expect(screen.getByText('Analytics')).toBeInTheDocument();
    expect(screen.getByText('Not available')).toBeInTheDocument();
  });

  it('sorts its response times by a column, kept in the address (F-080)', async () => {
    platform();
    const { user, router } = renderApp('/platform');

    await user.click(await screen.findByRole('button', { name: 'Show as table' }));
    const table = screen.getByRole('table', { name: 'Response time per interval' });
    const firstRow = () => within(table).getAllByRole('row')[1];
    expect(firstRow()).not.toHaveTextContent('110 ms');

    await user.click(within(table).getByRole('button', { name: 'p50' }));

    expect(firstRow()).toHaveTextContent('110 ms500 ms401100%');
    expect(router.state.location.search).toContain('sort.response=p50%3Aasc');
  });

  it('sorts its API areas by a column, kept in the address (F-080)', async () => {
    platform();
    const { user, router } = renderApp('/platform');

    const table = await screen.findByRole('table', { name: 'Requests per API area' });
    const areas = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getByRole('rowheader').textContent);
    expect(areas()).toEqual(['Builds', 'Work items']);

    await user.click(within(table).getByRole('button', { name: 'Requests' }));

    expect(areas()).toEqual(['Work items', 'Builds']);
    expect(router.state.location.search).toContain('sort.areas=requests%3Aasc');
  });

  it('sorts its stuck projects by a column, kept in the address (F-080)', async () => {
    platform(
      response({
        stuckProjects: [
          {
            collection: 'DefaultCollection',
            name: 'Zeta',
            state: 'createPending',
            lastUpdateTime: minutesAgo(180),
          },
          {
            collection: 'DefaultCollection',
            name: 'alpha',
            state: 'deleting',
            lastUpdateTime: minutesAgo(90),
          },
        ],
      }),
    );
    const { user, router } = renderApp('/platform');

    const table = await screen.findByRole('table', { name: 'Projects stuck being created or deleted' });
    const names = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getAllByRole('cell')[0]?.textContent);
    expect(names()).toEqual(['Zeta', 'alpha']);

    await user.click(within(table).getByRole('button', { name: 'Project' }));

    expect(names()).toEqual(['alpha', 'Zeta']);
    expect(router.state.location.search).toContain('sort.stuck=project%3Aasc');
  });

  it('says so when no project is stuck', async () => {
    platform(response({ stuckProjects: [] }));
    renderApp('/platform');

    expect(await screen.findByText('No projects are stuck being created or deleted.')).toBeInTheDocument();
  });

  it('keeps the window in the address and ignores one the endpoint would refuse', async () => {
    const requests = platform();
    const { user, router } = renderApp('/platform?window=30d');

    await screen.findByRole('region', { name: 'Summary' });
    expect(requests.at(-1)?.searchParams.get('window')).toBe('24h');
    await user.click(screen.getByRole('button', { name: 'Last 7 days' }));

    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get('window')).toBe('7d');
    });
    expect(router.state.location.search).toBe('?window=7d');
  });

  it('shows when its data was updated, ticking, and warns while collection is late or failing (F-034)', async () => {
    platform(response({ freshness: [fresh('late', minutesAgo(40))] }));
    renderApp('/platform');

    const note = await waitForNote();
    expect(note).toHaveTextContent('Updated 40 min ago · collection is late');
    expect(note).toHaveAttribute('data-freshness', 'late');
  });

  it('warns when the data is stale and still shows it', async () => {
    platform(response({ freshness: [fresh('late', minutesAgo(40))] }));
    renderApp('/platform');

    expect(await screen.findByText('Data as of 40 min ago. Collection is late.')).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'Summary' })).toBeInTheDocument();
  });

  it('has no serious accessibility violations with data', async () => {
    platform(
      response({
        status: 'degraded',
        reasons: ['Response time (p95) over the last 15 minutes is over 2 seconds.'],
      }),
    );
    renderApp('/platform');
    await screen.findByRole('table', { name: 'Requests per API area' });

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
