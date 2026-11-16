import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import { writeConnectionPreference } from '@/lib/preferences';
import { agent, minutesAgo, pool, problem, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';
const otherConnectionId = 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb';

type Freshness = { collection: string; asOf: string | null; collectorState: string };

function fresh(
  collection = 'DefaultCollection',
  collectorState = 'ok',
  asOf: string | null = minutesAgo(0),
): Freshness {
  return { collection, asOf, collectorState };
}

/** One connection, with the given pools and, per pool id, its agents. */
function board(
  pools: ReturnType<typeof pool>[],
  agentsByPool: Record<number, ReturnType<typeof agent>[]> = {},
  freshness: Freshness[] = [fresh()],
) {
  const agentRequests: string[] = [];
  server.use(
    http.get('*/api/connections', () => HttpResponse.json([{ id: connectionId, name: 'Prod ADO' }])),
    http.get('*/api/ops/pools', () => HttpResponse.json({ connectionId, freshness, pools })),
    http.get('*/api/ops/pools/:poolId/agents', ({ params, request }) => {
      agentRequests.push(request.url);
      const poolId = Number(params.poolId);
      return HttpResponse.json({
        connectionId,
        collection: new URL(request.url).searchParams.get('collection') ?? 'DefaultCollection',
        poolId,
        asOf: minutesAgo(0),
        baselineVersion: '3.230.0',
        agents: agentsByPool[poolId] ?? [],
      });
    }),
  );
  return agentRequests;
}

function table() {
  return screen.getByRole('table');
}

function rowNames(): string[] {
  return within(table())
    .getAllByRole('row')
    .slice(1)
    .map((row) => within(row).getAllByRole('cell')[0]?.textContent ?? '');
}

describe('agents page', () => {
  it('asks Admins to add a connection when there is none', async () => {
    renderApp('/agents');

    expect(await screen.findByText('No Azure DevOps connection yet')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Add a connection in Settings' })).toHaveAttribute(
      'href',
      '/settings',
    );
  });

  it('tells other users to ask an administrator for a connection', async () => {
    server.use(http.get('*/api/me', () => HttpResponse.json(viewerUser)));
    renderApp('/agents');

    expect(
      await screen.findByText('Ask an administrator to add a connection to Azure DevOps.'),
    ).toBeInTheDocument();
  });

  it('shows a loading state while the pools load', async () => {
    board([]);
    server.use(
      http.get('*/api/ops/pools', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    renderApp('/agents');

    expect(await screen.findByRole('status', { name: 'Loading agents' })).toBeInTheDocument();
  });

  it('shows an error with a retry that recovers', async () => {
    board([pool()], { 1: [agent()] });
    let fail = true;
    server.use(
      http.get('*/api/ops/pools', () =>
        fail
          ? problem(500, 'An error occurred while processing your request.')
          : HttpResponse.json({ connectionId, freshness: [fresh()], pools: [pool()] }),
      ),
    );
    const { user } = renderApp('/agents');

    expect(await screen.findByRole('alert')).toHaveTextContent('Agents could not be loaded.');
    fail = false;
    await user.click(screen.getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('button', { name: /Linux/ })).toBeInTheDocument();
  });

  it('says when the agents have not been collected yet', async () => {
    board([], {}, [fresh('DefaultCollection', 'never', null)]);
    renderApp('/agents');

    expect(await screen.findByText('Not collected yet')).toBeInTheDocument();
  });

  it('shows one card per pool with its counts and selects the first', async () => {
    board(
      [
        pool({
          poolName: 'Linux',
          poolId: 1,
          total: 6,
          online: 5,
          offline: 1,
          busy: 2,
          idle: 3,
          disabled: 0,
        }),
        pool({ poolName: 'Windows', poolId: 2, total: 12, online: 12, busy: 0, idle: 12 }),
      ],
      { 1: [agent()] },
    );
    renderApp('/agents');

    const linux = await screen.findByRole('button', { name: /Linux/ });
    expect(linux).toHaveAttribute('aria-pressed', 'true');
    expect(screen.getByRole('button', { name: /Windows/ })).toHaveAttribute('aria-pressed', 'false');
    expect(within(linux).getByText('6 agents')).toBeInTheDocument();
    expect(within(linux).getByText('5 online')).toBeInTheDocument();
    expect(within(linux).getByText('1 offline')).toBeInTheDocument();
    expect(within(linux).getByText('2 busy')).toBeInTheDocument();
    expect(within(linux).getByText('3 idle')).toBeInTheDocument();
    expect(within(linux).getByText('0 disabled')).toBeInTheDocument();
  });

  it('groups pools by collection when the connection has several', async () => {
    board(
      [
        pool({ collection: 'DefaultCollection', poolName: 'Linux' }),
        pool({ collection: 'Second', poolId: 7, poolName: 'Mac' }),
      ],
      { 1: [agent()] },
      [fresh('DefaultCollection'), fresh('Second')],
    );
    renderApp('/agents');

    expect(await screen.findByRole('heading', { level: 2, name: 'DefaultCollection' })).toBeInTheDocument();
    expect(screen.getByRole('heading', { level: 2, name: 'Second' })).toBeInTheDocument();
  });

  it("shows the chosen pool's agents with their job, last result, and time offline", async () => {
    board([pool({ total: 3 })], {
      1: [
        agent({
          id: 1,
          name: 'agent-01',
          busy: true,
          currentJobName: 'Nightly',
          currentRunName: '20261116.3',
          currentJobStartedAt: minutesAgo(12),
          lastJobResult: 'failed',
          lastJobFinishedAt: minutesAgo(40),
        }),
        agent({ id: 2, name: 'agent-02', status: 'offline', statusChangedAt: minutesAgo(125) }),
        agent({ id: 3, name: 'agent-03', enabled: false }),
      ],
    });
    renderApp('/agents');

    await screen.findByRole('table');
    const [busy, offline, disabled] = within(table()).getAllByRole('row').slice(1);
    expect(busy).toHaveTextContent('Nightly #20261116.3');
    expect(busy).toHaveTextContent('since 12 min');
    expect(busy).toHaveTextContent('Failed');
    expect(busy).toHaveTextContent('40 min ago');
    expect(offline).toHaveTextContent('Offline');
    expect(offline).toHaveTextContent('2 h');
    expect(disabled).toHaveTextContent('Disabled');
  });

  it('switches to another pool when its card is chosen', async () => {
    const requests = board(
      [pool({ poolId: 1, poolName: 'Linux' }), pool({ poolId: 2, poolName: 'Windows' })],
      {
        1: [agent({ name: 'linux-agent' })],
        2: [agent({ id: 9, name: 'windows-agent' })],
      },
    );
    const { user } = renderApp('/agents');

    await screen.findByText('linux-agent');
    await user.click(screen.getByRole('button', { name: /Windows/ }));

    expect(await screen.findByText('windows-agent')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Windows/ })).toHaveAttribute('aria-pressed', 'true');
    expect(requests.at(-1)).toContain('/pools/2/agents');
  });

  it('reuses a pool seen moments ago instead of fetching it again', async () => {
    const requests = board(
      [pool({ poolId: 1, poolName: 'Linux' }), pool({ poolId: 2, poolName: 'Windows' })],
      {
        1: [agent({ name: 'linux-agent' })],
        2: [agent({ id: 9, name: 'windows-agent' })],
      },
    );
    const { user } = renderApp('/agents');

    await screen.findByText('linux-agent');
    await user.click(screen.getByRole('button', { name: /Windows/ }));
    await screen.findByText('windows-agent');
    await user.click(screen.getByRole('button', { name: /Linux/ }));
    await screen.findByText('linux-agent');

    expect(requests.filter((url) => url.includes('/pools/1/agents'))).toHaveLength(1);
  });

  it('highlights only the chosen pool card', async () => {
    board([pool({ poolId: 1, poolName: 'Linux' }), pool({ poolId: 2, poolName: 'Windows' })], {
      1: [agent({ name: 'linux-agent' })],
      2: [agent({ id: 9, name: 'windows-agent' })],
    });
    const { user } = renderApp('/agents');

    const linux = await screen.findByRole('button', { name: /Linux/ });
    expect(within(linux).getByText('Selected')).toBeInTheDocument();
    expect(
      within(screen.getByRole('button', { name: /Windows/ })).queryByText('Selected'),
    ).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: /Windows/ }));

    expect(within(screen.getByRole('button', { name: /Windows/ })).getByText('Selected')).toBeInTheDocument();
    expect(
      within(screen.getByRole('button', { name: /Linux/ })).queryByText('Selected'),
    ).not.toBeInTheDocument();
  });

  it('switches between pools and back again without getting stuck', async () => {
    board(
      [pool({ poolId: 1, poolName: 'Linux', total: 2 }), pool({ poolId: 2, poolName: 'Windows', total: 3 })],
      {
        1: [agent({ id: 1, name: 'linux-01' }), agent({ id: 2, name: 'linux-02' })],
        2: [
          agent({ id: 7, name: 'windows-01' }),
          agent({ id: 8, name: 'windows-02' }),
          agent({ id: 9, name: 'windows-03' }),
        ],
      },
    );
    const { user } = renderApp('/agents');

    await screen.findByText('linux-01');
    await user.click(screen.getByRole('button', { name: /Linux/ }));
    await user.click(screen.getByRole('button', { name: /Windows/ }));
    expect(await screen.findByText('windows-03')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /Linux/ }));

    expect(await screen.findByText('linux-02')).toBeInTheDocument();
    expect(screen.queryByText('windows-01')).not.toBeInTheDocument();
  }, 10_000);

  it('sorts by a column and says which way', async () => {
    board([pool({ total: 3 })], {
      1: [
        agent({ id: 1, name: 'charlie' }),
        agent({ id: 2, name: 'alpha' }),
        agent({ id: 3, name: 'bravo' }),
      ],
    });
    const { user } = renderApp('/agents');

    await screen.findByText('charlie');
    expect(rowNames()).toEqual(['alpha', 'bravo', 'charlie']);
    expect(screen.getByRole('columnheader', { name: /Agent/ })).toHaveAttribute('aria-sort', 'ascending');

    await user.click(screen.getByRole('button', { name: 'Agent' }));

    expect(rowNames()).toEqual(['charlie', 'bravo', 'alpha']);
    expect(screen.getByRole('columnheader', { name: /Agent/ })).toHaveAttribute('aria-sort', 'descending');
  });

  it('filters the agents by name', async () => {
    board([pool({ total: 3 })], {
      1: [
        agent({ id: 1, name: 'build-01' }),
        agent({ id: 2, name: 'build-02' }),
        agent({ id: 3, name: 'deploy-01' }),
      ],
    });
    const { user } = renderApp('/agents');

    await user.type(await screen.findByLabelText('Filter agents by name'), 'deploy');

    expect(rowNames()).toEqual(['deploy-01']);
  });

  it('marks agents on another version and counts them on the card', async () => {
    board([pool({ total: 3, driftedAgents: 2 })], {
      1: [
        agent({ id: 1, name: 'level' }),
        agent({ id: 2, name: 'behind', version: '3.229.0', versionDrift: 'older' }),
        agent({ id: 3, name: 'ahead', version: '3.231.0', versionDrift: 'newer' }),
      ],
    });
    renderApp('/agents');

    expect(await screen.findByText('2 on another version')).toBeInTheDocument();
    expect(await screen.findByText('Older than 3.230.0')).toBeInTheDocument();
    expect(screen.getByText('Newer than 3.230.0')).toBeInTheDocument();
  });

  it('says when a pool has no agents', async () => {
    board([pool({ total: 0, online: 0, idle: 0 })], { 1: [] });
    renderApp('/agents');

    expect(await screen.findByText('No agents in this pool.')).toBeInTheDocument();
  });

  it.each([
    ['late', 'Data as of 6 min ago. Collection is late.'],
    ['failing', 'Data as of 6 min ago. Collection is failing.'],
  ])('warns when the collector is %s and keeps showing the last data', async (state, text) => {
    board([pool()], { 1: [agent({ name: 'still-shown' })] }, [
      fresh('DefaultCollection', state, minutesAgo(6)),
    ]);
    renderApp('/agents');

    expect(await screen.findByText(text)).toBeInTheDocument();
    expect(await screen.findByText('still-shown')).toBeInTheDocument();
  });

  it('follows the connection chosen in the header', async () => {
    const poolRequests: string[] = [];
    server.use(
      http.get('*/api/connections', () =>
        HttpResponse.json([
          { id: connectionId, name: 'Prod ADO' },
          { id: otherConnectionId, name: 'Test ADO' },
        ]),
      ),
      http.get('*/api/ops/pools', ({ request }) => {
        poolRequests.push(request.url);
        return HttpResponse.json({
          connectionId,
          freshness: [fresh('DefaultCollection', 'never', null)],
          pools: [],
        });
      }),
    );
    writeConnectionPreference(connectionId);
    const { user } = renderApp('/agents');

    await screen.findByText('Not collected yet');
    await user.selectOptions(screen.getByRole('combobox', { name: 'Connection' }), 'Test ADO');

    await waitFor(() => {
      expect(poolRequests.at(-1)).toContain(`connectionId=${otherConnectionId}`);
    });
  });

  it('is accessible with data', async () => {
    board([pool({ total: 2, driftedAgents: 1 })], {
      1: [
        agent({ id: 1, name: 'agent-01' }),
        agent({ id: 2, name: 'agent-02', version: '3.229.0', versionDrift: 'older' }),
      ],
    });
    renderApp('/agents');
    await screen.findByText('agent-02');

    const results = await axe.run(document.body, {
      resultTypes: ['violations'],
      rules: { 'color-contrast': { enabled: false } },
    });

    expect(
      results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical').map((v) => v.id),
    ).toEqual([]);
  });
});
