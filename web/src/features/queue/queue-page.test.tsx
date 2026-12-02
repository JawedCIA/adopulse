import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import type { CollectionFreshness } from '@/features/ops/api';
import { minutesAgo, pool as agentPool, problem, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

import type { PoolQueue, WaitSlice, WaitsResponse } from './api';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';

type Freshness = CollectionFreshness;

function fresh(
  collectorState: Freshness['collectorState'] = 'ok',
  asOf: string | null = minutesAgo(0),
): Freshness {
  // The queue is server-wide (F-081): one freshness entry with no collection.
  return { collection: null, asOf, collectorState };
}

function poolQueue(overrides: Partial<PoolQueue> = {}): PoolQueue {
  return {
    poolId: 1,
    poolName: 'Linux',
    queued: 0,
    running: 0,
    oldestQueuedAt: null,
    longestWaitSeconds: null,
    ...overrides,
  };
}

const hour = Date.parse('2026-11-17T09:00:00Z');

function slices(values: ([number, number, number] | null)[]): WaitSlice[] {
  return values.map((value, index) => ({
    start: new Date(hour + index * 3_600_000).toISOString(),
    jobs: value?.[0] ?? 0,
    p50Seconds: value?.[1] ?? null,
    p95Seconds: value?.[2] ?? null,
  }));
}

function waits(overrides: Partial<WaitsResponse> = {}): WaitsResponse {
  const all = overrides.slices ?? slices([[3, 20, 90], null, [1, 300, 300]]);
  return {
    connectionId,
    range: '24h',
    poolId: null,
    sliceSeconds: 3600,
    from: all[0]?.start ?? new Date(hour).toISOString(),
    to: new Date(hour + all.length * 3_600_000).toISOString(),
    jobs: all.reduce((sum, slice) => sum + slice.jobs, 0),
    p50Seconds: 30,
    p95Seconds: 300,
    freshness: [fresh()],
    slices: all,
    ...overrides,
  };
}

/** One connection with the given queue and wait data; returns the wait requests' URLs. */
function queueBoard(
  pools: PoolQueue[],
  waitsBody: WaitsResponse | ((url: URL) => WaitsResponse) = waits(),
  freshness: Freshness[] = [fresh()],
  offlineByPool: Record<number, number> = {},
  collections = ['DefaultCollection'],
) {
  const waitRequests: URL[] = [];
  const queueRequests: URL[] = [];
  const poolRequests: URL[] = [];
  server.use(
    http.get('*/api/connections', () =>
      HttpResponse.json([{ id: connectionId, name: 'Prod ADO', collections }]),
    ),
    http.get('*/api/ops/queue', ({ request }) => {
      queueRequests.push(new URL(request.url));
      return HttpResponse.json({ connectionId, freshness, pools });
    }),
    // The agents' pools, for the chips' offline marks.
    http.get('*/api/ops/pools', ({ request }) => {
      poolRequests.push(new URL(request.url));
      return HttpResponse.json({
        connectionId,
        freshness,
        pools: pools.map((candidate) =>
          agentPool({
            poolId: candidate.poolId,
            poolName: candidate.poolName,
            offline: offlineByPool[candidate.poolId] ?? 0,
          }),
        ),
      });
    }),
    http.get('*/api/ops/queue/waits', ({ request }) => {
      const url = new URL(request.url);
      waitRequests.push(url);
      return HttpResponse.json(typeof waitsBody === 'function' ? waitsBody(url) : waitsBody);
    }),
  );
  return Object.assign(waitRequests, { queueRequests, poolRequests });
}

/** The pool card a heading belongs to. */
function card(heading: HTMLElement) {
  const article = heading.closest('article');
  if (article === null) {
    throw new Error('The heading is not inside a pool card.');
  }
  return within(article);
}

describe('queue page', () => {
  it('asks Admins to add a connection when there is none', async () => {
    renderApp('/queue');

    expect(await screen.findByText('No Azure DevOps connection yet')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Add a connection in Settings' })).toHaveAttribute(
      'href',
      '/settings',
    );
  });

  it('tells other users to ask an administrator for a connection', async () => {
    server.use(http.get('*/api/me', () => HttpResponse.json(viewerUser)));
    renderApp('/queue');

    expect(
      await screen.findByText('Ask an administrator to add a connection to Azure DevOps.'),
    ).toBeInTheDocument();
  });

  it('shows a loading state while the queue loads', async () => {
    queueBoard([]);
    server.use(
      http.get('*/api/ops/queue', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    renderApp('/queue');

    expect(await screen.findByRole('status', { name: 'Loading the queue' })).toBeInTheDocument();
  });

  it('offers a retry when the queue fails to load', async () => {
    let calls = 0;
    queueBoard([poolQueue()]);
    server.use(
      http.get('*/api/ops/queue', () => {
        calls += 1;
        return calls === 1
          ? problem(500, 'Server error')
          : HttpResponse.json({ connectionId, freshness: [fresh()], pools: [poolQueue()] });
      }),
    );
    const { user } = renderApp('/queue');

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('The queue could not be loaded.');
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('heading', { name: 'Linux' })).toBeInTheDocument();
  });

  it('says Not collected yet without naming a collection from an old address (F-081)', async () => {
    queueBoard([], waits({ jobs: 0, slices: slices([null, null]) }), [fresh('never', null)], {}, [
      'DefaultCollection',
      'Archive',
    ]);
    renderApp('/queue?collection=Archive');

    expect(await within(screen.getByRole('main')).findByText('Not collected yet')).toBeInTheDocument();
    expect(screen.queryByText(/Archive/)).toBeNull();
  });

  it('says when the queue has not been collected yet', async () => {
    queueBoard([], waits({ jobs: 0, slices: slices([null, null]) }), [fresh('never', null)]);
    renderApp('/queue');

    expect(await within(screen.getByRole('main')).findByText('Not collected yet')).toBeInTheDocument();
    expect(screen.queryByRole('img', { name: /^Wait time for/ })).not.toBeInTheDocument();
  });

  it('shows a card per pool with queued, running, and the longest wait', async () => {
    queueBoard([
      poolQueue({ queued: 3, running: 2, oldestQueuedAt: minutesAgo(5), longestWaitSeconds: 95 }),
      poolQueue({ poolId: 2, poolName: 'Windows', running: 4 }),
    ]);
    renderApp('/queue');

    const linux = card(await screen.findByRole('heading', { name: 'Linux' }));
    expect(linux.getByText('Queued').nextSibling).toHaveTextContent('3');
    expect(linux.getByText('Running').nextSibling).toHaveTextContent('2');
    expect(linux.getByText('Longest wait').nextSibling).toHaveTextContent('1 min 35 s');
    const windows = card(screen.getByRole('heading', { name: 'Windows' }));
    expect(windows.getByText('Longest wait').nextSibling).toHaveTextContent('None waiting');
  });

  it('draws the wait chart with a label that says what it shows', async () => {
    queueBoard([poolQueue()]);
    renderApp('/queue');

    const chart = await screen.findByRole('img', {
      name: 'Wait time for all pools over the last 24 hours: 4 jobs, median 30 s, 95th percentile 5 min',
    });
    expect(chart).toBeInTheDocument();
  });

  it('shows the same numbers as a table on request', async () => {
    queueBoard([poolQueue()]);
    const { user } = renderApp('/queue');

    await user.click(await screen.findByRole('button', { name: 'Show as table' }));

    const table = screen.getByRole('table', { name: 'Wait time per hour' });
    const rows = within(table)
      .getAllByRole('row')
      .slice(1)
      .map((row) =>
        within(row)
          .getAllByRole('cell')
          .map((cell) => cell.textContent)
          .slice(1),
      );
    expect(rows).toEqual([
      ['3', '20 s', '1 min 30 s'],
      ['0', '–', '–'],
      ['1', '5 min', '5 min'],
    ]);
    expect(screen.queryByRole('img', { name: /^Wait time for/ })).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Show as chart' }));
    expect(screen.getByRole('img', { name: /^Wait time for/ })).toBeInTheDocument();
  });

  it('sorts its wait times by a column, kept in the address (F-080)', async () => {
    queueBoard([poolQueue()]);
    const { user, router } = renderApp('/queue');

    await user.click(await screen.findByRole('button', { name: 'Show as table' }));
    const table = screen.getByRole('table', { name: 'Wait time per hour' });
    const jobs = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getAllByRole('cell')[1]?.textContent);
    expect(jobs()).toEqual(['3', '0', '1']);

    await user.click(within(table).getByRole('button', { name: 'Jobs' }));

    expect(jobs()).toEqual(['0', '1', '3']);
    expect(router.state.location.search).toContain('sort.waits=jobs%3Aasc');
  });

  it('asks for the chosen range, 24 hours by default', async () => {
    const requests = queueBoard([poolQueue()], (url) =>
      waits({ range: (url.searchParams.get('range') ?? '24h') as WaitsResponse['range'] }),
    );
    const { user } = renderApp('/queue');

    expect(await screen.findByRole('button', { name: '24h' })).toHaveAttribute('aria-pressed', 'true');
    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get('range')).toBe('24h');
    });
    await user.click(screen.getByRole('button', { name: '7d' }));

    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get('range')).toBe('7d');
    });
    expect(screen.getByRole('button', { name: '7d' })).toHaveAttribute('aria-pressed', 'true');
  });

  it('narrows the chart to the pool chosen with the chips, and keeps it in the address', async () => {
    const requests = queueBoard([poolQueue(), poolQueue({ poolId: 2, poolName: 'Windows' })]);
    const { user, router } = renderApp('/queue');

    await user.click(await screen.findByRole('radio', { name: /^Windows/ }));

    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get('poolId')).toBe('2');
    });
    expect(requests.at(-1)?.searchParams.has('collection')).toBe(false);
    expect(router.state.location.search).toBe('?pool=2');
    expect(screen.getByRole('heading', { name: 'Wait time: Windows' })).toBeInTheDocument();
  });

  it('counts queued jobs on the chips and marks pools with offline agents', async () => {
    queueBoard(
      [poolQueue({ queued: 3 }), poolQueue({ poolId: 2, poolName: 'Windows', queued: 1 })],
      waits(),
      [fresh()],
      { 2: 2 },
    );
    renderApp('/queue');

    expect(await screen.findByRole('radio', { name: 'All, 4 queued' })).toHaveAttribute(
      'aria-checked',
      'true',
    );
    expect(screen.getByRole('radio', { name: 'Linux, 3 queued' })).toBeInTheDocument();
    expect(await screen.findByRole('radio', { name: 'Windows, 1 queued, 2 offline' })).toBeInTheDocument();
  });

  it('opens on the pool named in the address', async () => {
    const requests = queueBoard([poolQueue(), poolQueue({ poolId: 2, poolName: 'Windows' })]);
    renderApp('/queue?pool=2');

    expect(await screen.findByRole('radio', { name: /^Windows/ })).toHaveAttribute('aria-checked', 'true');
    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get('poolId')).toBe('2');
    });
  });

  it('has no Collection filter and lists each pool once for a two-collection connection (F-081)', async () => {
    const requests = queueBoard(
      [poolQueue({ queued: 3 }), poolQueue({ poolId: 2, poolName: 'Windows', queued: 1 })],
      waits(),
      [fresh()],
      {},
      ['DefaultCollection', 'Archive'],
    );
    // An address from before F-081 may still name a collection; the page ignores it.
    renderApp('/queue?collection=Archive');

    expect(await screen.findByRole('radio', { name: 'All, 4 queued' })).toBeInTheDocument();
    expect(screen.queryByRole('combobox', { name: 'Collection' })).toBeNull();
    expect(screen.getAllByRole('heading', { level: 3 }).map((heading) => heading.textContent)).toEqual([
      'Linux',
      'Windows',
    ]);
    const linux = card(screen.getByRole('heading', { name: 'Linux' }));
    expect(linux.queryByText('DefaultCollection')).toBeNull();
    expect(
      screen.getByText('Agent pools belong to the server, so they are the same for every collection.'),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(requests.length).toBeGreaterThan(0);
    });
    for (const url of [...requests, ...requests.queueRequests, ...requests.poolRequests]) {
      expect(url.searchParams.has('collection')).toBe(false);
    }
  });

  it('treats a link from before F-081, which named the collection, as a pool no longer listed (F-081)', async () => {
    queueBoard([poolQueue(), poolQueue({ poolId: 2, poolName: 'Windows' })]);
    renderApp('/queue?pool=DefaultCollection%2F2');

    expect(
      await screen.findByText('The pool in the link is no longer listed, so all pools are shown.'),
    ).toBeInTheDocument();
    expect(screen.getByRole('radio', { name: /^All/ })).toHaveAttribute('aria-checked', 'true');
  });

  it('says when no jobs were assigned in the range', async () => {
    queueBoard(
      [poolQueue()],
      waits({ jobs: 0, p50Seconds: null, p95Seconds: null, slices: slices([null, null]) }),
    );
    renderApp('/queue');

    expect(await screen.findByText('No jobs got an agent in the last 24 hours.')).toBeInTheDocument();
    expect(screen.queryByRole('img', { name: /^Wait time for/ })).not.toBeInTheDocument();
  });

  it('offers a retry when the wait times fail to load', async () => {
    queueBoard([poolQueue()]);
    server.use(http.get('*/api/ops/queue/waits', () => problem(500, 'Server error')));
    renderApp('/queue');

    expect(await screen.findByRole('alert')).toHaveTextContent('Wait times could not be loaded.');
  });

  it('shows when its data was updated, ticking, and warns while collection is late or failing (F-034)', async () => {
    queueBoard([poolQueue({ queued: 2 })], waits(), [fresh('failing', minutesAgo(12))]);
    renderApp('/queue');

    const note = await waitForNote();
    expect(note).toHaveTextContent('Updated 12 min ago · collection is failing');
    expect(note).toHaveAttribute('data-freshness', 'failing');
  });

  it('warns when the data is stale and still shows it', async () => {
    queueBoard([poolQueue({ queued: 2 })], waits(), [fresh('failing', minutesAgo(12))]);
    renderApp('/queue');

    expect(await screen.findByText('Data as of 12 min ago. Collection is failing.')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Linux' })).toBeInTheDocument();
  });

  it('has no serious accessibility violations with data', async () => {
    queueBoard([poolQueue({ queued: 1, longestWaitSeconds: 30, oldestQueuedAt: minutesAgo(1) })]);
    renderApp('/queue');
    await screen.findByRole('img', { name: /^Wait time for/ });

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
