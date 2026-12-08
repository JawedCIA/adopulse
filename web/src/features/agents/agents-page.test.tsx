import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import { writeConnectionPreference } from '@/lib/preferences';
import { agent, minutesAgo, pool, problem, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

/** The item at an index, failing the test when there is none. */
function nth<T>(items: readonly T[], index: number): T {
  const item = items[index];
  if (item === undefined) {
    throw new Error(`no item at ${String(index)}`);
  }
  return item;
}

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';
const otherConnectionId = 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb';

type Freshness = { collection: string | null; asOf: string | null; collectorState: string };

/** The pools' one freshness entry: server-wide, so no collection (F-081). */
function fresh(collectorState = 'ok', asOf: string | null = minutesAgo(0)): Freshness {
  return { collection: null, asOf, collectorState };
}

/**
 * One connection, with the given pools and, per pool id, its agents (served by GET /api/ops/agents
 * with each agent's pool). Returns the URLs of the all-agents requests.
 */
function board(
  pools: ReturnType<typeof pool>[],
  agentsByPool: Record<number, ReturnType<typeof agent>[]> = {},
  freshness: Freshness[] = [fresh()],
  collections = ['DefaultCollection'],
) {
  const agentRequests: string[] = [];
  server.use(
    http.get('*/api/connections', () =>
      HttpResponse.json([{ id: connectionId, name: 'Prod ADO', collections }]),
    ),
    http.get('*/api/ops/pools', () => HttpResponse.json({ connectionId, freshness, pools })),
    http.get('*/api/ops/agents', ({ request }) => {
      agentRequests.push(request.url);
      const agents = pools.flatMap((candidate) =>
        (agentsByPool[candidate.poolId] ?? []).map((item) => ({
          ...item,
          poolId: candidate.poolId,
          poolName: candidate.poolName,
        })),
      );
      return HttpResponse.json({ connectionId, freshness, agents });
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

function chip(name: RegExp) {
  return within(screen.getByRole('radiogroup', { name: 'Pool' })).getByRole('radio', { name });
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

    expect(await screen.findByRole('radio', { name: /^Linux/ })).toBeInTheDocument();
  });

  it('shows an error with a retry when the agent list fails', async () => {
    board([pool()], { 1: [agent({ name: 'back-again' })] });
    let fail = true;
    server.use(
      http.get('*/api/ops/agents', () =>
        fail
          ? problem(500, 'An error occurred while processing your request.')
          : HttpResponse.json({
              connectionId,
              freshness: [fresh()],
              agents: [
                {
                  ...agent({ name: 'back-again' }),
                  poolId: 1,
                  poolName: 'Linux',
                },
              ],
            }),
      ),
    );
    const { user } = renderApp('/agents');

    expect(await screen.findByRole('alert')).toHaveTextContent('Agents could not be loaded.');
    fail = false;
    await user.click(screen.getByRole('button', { name: 'Try again' }));

    expect(await screen.findByText('back-again')).toBeInTheDocument();
  });

  it('says Not collected yet without naming a collection from an old address (F-081)', async () => {
    board([], {}, [fresh('never', null)], ['DefaultCollection', 'Archive']);
    renderApp('/agents?collection=Archive');

    expect(await within(screen.getByRole('main')).findByText('Not collected yet')).toBeInTheDocument();
    expect(screen.queryByText(/Archive/)).toBeNull();
  });

  it('says when the agents have not been collected yet', async () => {
    board([], {}, [fresh('never', null)]);
    renderApp('/agents');

    expect(await within(screen.getByRole('main')).findByText('Not collected yet')).toBeInTheDocument();
  });

  it('shows a chip per pool sorted by name with its agent count, and All by default', async () => {
    board(
      [
        pool({ poolName: 'Windows', poolId: 2, total: 12, online: 12, offline: 0 }),
        pool({ poolName: 'linux', poolId: 1, total: 6, online: 5, offline: 1 }),
      ],
      { 1: [agent()] },
    );
    renderApp('/agents');

    const all = await screen.findByRole('radio', { name: 'All, 18 agents' });
    expect(all).toHaveAttribute('aria-checked', 'true');
    const radios = within(screen.getByRole('radiogroup', { name: 'Pool' })).getAllByRole('radio');
    expect(radios.map((radio) => radio.getAttribute('aria-label'))).toEqual([
      'All, 18 agents',
      'linux, 6 agents, 1 offline',
      'Windows, 12 agents',
    ]);
    expect(within(chip(/^linux/)).getByText('1 offline')).toBeInTheDocument();
    expect(radios.slice(1).map((radio) => radio.getAttribute('aria-checked'))).toEqual(['false', 'false']);
  });

  it('moves the choice with the arrow keys, keeping only the chosen chip in the tab order', async () => {
    board([pool({ poolId: 1, poolName: 'Linux' }), pool({ poolId: 2, poolName: 'Windows' })], {
      1: [agent({ name: 'linux-agent' })],
      2: [agent({ id: 9, name: 'windows-agent' })],
    });
    const { user } = renderApp('/agents');

    await screen.findByText('linux-agent');
    await user.click(chip(/^All/));
    await user.keyboard('{ArrowRight}');

    expect(chip(/^Linux/)).toHaveAttribute('aria-checked', 'true');
    expect(chip(/^Linux/)).toHaveFocus();
    expect(chip(/^Linux/)).toHaveAttribute('tabindex', '0');
    expect(chip(/^All/)).toHaveAttribute('tabindex', '-1');
    await user.keyboard('{End}');
    expect(chip(/^Windows/)).toHaveAttribute('aria-checked', 'true');
    await user.keyboard('{ArrowRight}');
    expect(chip(/^All/)).toHaveAttribute('aria-checked', 'true');
  });

  it('has no Collection filter or column and lists each pool once for a two-collection connection (F-081)', async () => {
    const poolRequests: URL[] = [];
    const agentRequests = board(
      [pool({ poolId: 1, poolName: 'Linux', total: 1 }), pool({ poolId: 7, poolName: 'Mac', total: 1 })],
      { 1: [agent({ name: 'linux-agent' })], 7: [agent({ id: 9, name: 'mac-agent' })] },
      [fresh()],
      ['DefaultCollection', 'Archive'],
    );
    const record = ({ request }: { request: Request }) => {
      if (new URL(request.url).pathname === '/api/ops/pools') {
        poolRequests.push(new URL(request.url));
      }
    };
    server.events.on('request:start', record);
    // An address from before F-081 may still name a collection; the page ignores it.
    renderApp('/agents?collection=Archive');

    await screen.findByText('mac-agent');
    expect(screen.queryByRole('combobox', { name: 'Collection' })).toBeNull();
    expect(screen.queryByRole('columnheader', { name: /Collection/ })).toBeNull();
    expect(screen.queryByRole('group', { name: 'DefaultCollection' })).toBeNull();
    const radios = within(screen.getByRole('radiogroup', { name: 'Pool' })).getAllByRole('radio');
    expect(radios.map((radio) => radio.getAttribute('aria-label'))).toEqual([
      'All, 2 agents',
      'Linux, 1 agent',
      'Mac, 1 agent',
    ]);
    expect(rowNames()).toEqual(['linux-agent', 'mac-agent']);
    expect(
      screen.getByText('Agent pools belong to the server, so they are the same for every collection.'),
    ).toBeInTheDocument();
    expect(poolRequests.length).toBeGreaterThan(0);
    expect(poolRequests.every((url) => !url.searchParams.has('collection'))).toBe(true);
    expect(agentRequests.every((url) => !new URL(url).searchParams.has('collection'))).toBe(true);
    server.events.removeListener('request:start', record);
  });

  it("shows the agents' job, last result, and time offline", async () => {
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

  it('shows every pool with a Pool column under All, and one pool without it', async () => {
    board([pool({ poolId: 1, poolName: 'Linux' }), pool({ poolId: 2, poolName: 'Windows' })], {
      1: [agent({ name: 'linux-agent' })],
      2: [agent({ id: 9, name: 'windows-agent' })],
    });
    const { user } = renderApp('/agents');

    await screen.findByText('linux-agent');
    expect(screen.getByText('windows-agent')).toBeInTheDocument();
    expect(screen.getByRole('table', { name: 'Agents in all pools' })).toBeInTheDocument();
    expect(screen.getByRole('columnheader', { name: /Pool/ })).toBeInTheDocument();

    await user.click(chip(/^Windows/));

    expect(await screen.findByRole('table', { name: 'Windows agents' })).toBeInTheDocument();
    expect(screen.queryByText('linux-agent')).not.toBeInTheDocument();
    expect(screen.queryByRole('columnheader', { name: /Pool/ })).not.toBeInTheDocument();
  });

  it('switching pools makes no new request: one list serves every pool', async () => {
    const requests = board(
      [pool({ poolId: 1, poolName: 'Linux' }), pool({ poolId: 2, poolName: 'Windows' })],
      {
        1: [agent({ name: 'linux-agent' })],
        2: [agent({ id: 9, name: 'windows-agent' })],
      },
    );
    const { user } = renderApp('/agents');

    await screen.findByText('linux-agent');
    await user.click(chip(/^Windows/));
    await user.click(chip(/^Linux/));
    await user.click(chip(/^All/));

    expect(requests).toHaveLength(1);
  });

  it('keeps the chosen pool in the address and reads it back', async () => {
    board([pool({ poolId: 1, poolName: 'Linux' }), pool({ poolId: 2, poolName: 'Windows' })], {
      1: [agent({ name: 'linux-agent' })],
      2: [agent({ id: 9, name: 'windows-agent' })],
    });
    const first = renderApp('/agents');

    await screen.findByText('linux-agent');
    await first.user.click(chip(/^Windows/));
    expect(first.router.state.location.search).toBe('?pool=2');
    first.unmount();

    renderApp('/agents?pool=2');
    expect(await screen.findByRole('radio', { name: /^Windows/ })).toHaveAttribute('aria-checked', 'true');
    expect(await screen.findByText('windows-agent')).toBeInTheDocument();
    expect(screen.queryByText('linux-agent')).not.toBeInTheDocument();
  });

  it('keeps the chosen pool in the address by its id alone (F-081)', async () => {
    board([pool({ poolId: 1, poolName: 'Linux' }), pool({ poolId: 2, poolName: 'Windows' })], {
      1: [agent({ name: 'linux-agent' })],
      2: [agent({ id: 9, name: 'windows-agent' })],
    });
    const { user, router } = renderApp('/agents');

    await user.click(await screen.findByRole('radio', { name: /^Windows/ }));

    expect(router.state.location.search).toBe('?pool=2');
    expect(await screen.findByRole('table', { name: 'Windows agents' })).toBeInTheDocument();
  });

  it('treats a link from before F-081, which named the collection, as a pool no longer listed (F-081)', async () => {
    board([pool({ poolId: 1, poolName: 'Linux' })], { 1: [agent({ name: 'linux-agent' })] });
    renderApp('/agents?pool=DefaultCollection%2F1');

    expect(
      await screen.findByText('The pool in the link is no longer listed, so all pools are shown.'),
    ).toBeInTheDocument();
    expect(screen.getByRole('radio', { name: /^All/ })).toHaveAttribute('aria-checked', 'true');
    expect(await screen.findByText('linux-agent')).toBeInTheDocument();
  });

  it('falls back to all pools with a note when the linked pool is gone', async () => {
    board([pool({ poolId: 1, poolName: 'Linux' })], { 1: [agent({ name: 'linux-agent' })] });
    renderApp('/agents?pool=99');

    expect(
      await screen.findByText('The pool in the link is no longer listed, so all pools are shown.'),
    ).toBeInTheDocument();
    expect(screen.getByRole('radio', { name: /^All/ })).toHaveAttribute('aria-checked', 'true');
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
    await user.click(chip(/^Linux/));
    await user.click(chip(/^Windows/));
    expect(await screen.findByText('windows-03')).toBeInTheDocument();
    await user.click(chip(/^Linux/));

    expect(await screen.findByText('linux-02')).toBeInTheDocument();
    expect(screen.queryByText('windows-01')).not.toBeInTheDocument();
  }, 10_000);

  it('shows 25 agents per page with paging that resets when the filter changes', async () => {
    const many = Array.from({ length: 30 }, (_, index) =>
      agent({ id: index + 1, name: `agent-${String(index + 1).padStart(2, '0')}` }),
    );
    board([pool({ total: 30 })], { 1: many });
    const { user } = renderApp('/agents');

    await screen.findByText('agent-01');
    expect(rowNames()).toHaveLength(25);
    expect(screen.getByText('1–25 of 30')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Previous' })).toBeDisabled();

    await user.click(screen.getByRole('button', { name: 'Next' }));
    expect(rowNames()).toEqual(['agent-26', 'agent-27', 'agent-28', 'agent-29', 'agent-30']);
    expect(screen.getByText('26–30 of 30')).toBeInTheDocument();

    await user.type(screen.getByLabelText('Filter agents by name'), 'agent-0');
    expect(rowNames()[0]).toBe('agent-01');
    expect(screen.queryByRole('navigation', { name: 'Agent pages' })).not.toBeInTheDocument();
  });

  it('goes back to the first page when a filter still spans several pages', async () => {
    const many = Array.from({ length: 60 }, (_, index) =>
      agent({ id: index + 1, name: `agent-${String(index + 1).padStart(2, '0')}` }),
    );
    board([pool({ total: 60 })], { 1: many });
    const { user } = renderApp('/agents');

    await screen.findByText('agent-01');
    await user.click(screen.getByRole('button', { name: 'Next' }));
    expect(rowNames()[0]).toBe('agent-26');

    // Still 60 matches, so only an explicit reset brings back the first page.
    await user.type(screen.getByLabelText('Filter agents by name'), 'agent-');

    expect(rowNames()[0]).toBe('agent-01');
    expect(screen.getByText('1–25 of 60')).toBeInTheDocument();
  });

  it('goes back to the first page when the sort changes (F-080)', async () => {
    const many = Array.from({ length: 60 }, (_, index) =>
      agent({ id: index + 1, name: `agent-${String(index + 1).padStart(2, '0')}` }),
    );
    board([pool({ total: 60 })], { 1: many });
    const { user } = renderApp('/agents');

    await screen.findByText('agent-01');
    await user.click(screen.getByRole('button', { name: 'Next' }));
    expect(rowNames()[0]).toBe('agent-26');

    await user.click(screen.getByRole('button', { name: 'Agent' }));

    expect(rowNames()[0]).toBe('agent-60');
    expect(screen.getByText('1–25 of 60')).toBeInTheDocument();
  });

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

  it('sorts its agents by a column, kept in the address (F-080)', async () => {
    board([pool({ total: 3 })], {
      1: [
        agent({ id: 1, name: 'alpha', version: '3.230.0' }),
        agent({ id: 2, name: 'bravo', version: '3.100.0' }),
        agent({ id: 3, name: 'charlie', version: '3.9.0' }),
      ],
    });
    const { user, router } = renderApp('/agents');

    await screen.findByText('charlie');
    expect(rowNames()).toEqual(['alpha', 'bravo', 'charlie']);

    await user.click(screen.getByRole('button', { name: 'Version' }));

    expect(rowNames()).toEqual(['charlie', 'bravo', 'alpha']);
    expect(screen.getByRole('columnheader', { name: /Version/ })).toHaveAttribute('aria-sort', 'ascending');
    expect(router.state.location.search).toContain('sort.agents=version%3Aasc');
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

  it("marks agents on another version against their own pool's baseline and counts them", async () => {
    board(
      [
        pool({ poolId: 1, poolName: 'Linux', total: 3, driftedAgents: 2, baselineVersion: '3.230.0' }),
        pool({ poolId: 2, poolName: 'Windows', total: 2, driftedAgents: 1, baselineVersion: '3.225.0' }),
      ],
      {
        1: [
          agent({ id: 1, name: 'level' }),
          agent({ id: 2, name: 'behind', version: '3.229.0', versionDrift: 'older' }),
          agent({ id: 3, name: 'ahead', version: '3.231.0', versionDrift: 'newer' }),
        ],
        2: [
          agent({ id: 4, name: 'win-level', version: '3.225.0' }),
          agent({ id: 5, name: 'win-ahead', version: '3.226.0', versionDrift: 'newer' }),
        ],
      },
    );
    const { user } = renderApp('/agents');

    expect(await screen.findByText('3 on another version')).toBeInTheDocument();
    expect(screen.getByText('Older than 3.230.0')).toBeInTheDocument();
    expect(screen.getByText('Newer than 3.230.0')).toBeInTheDocument();
    expect(screen.getByText('Newer than 3.225.0')).toBeInTheDocument();

    await user.click(chip(/^Linux/));
    expect(await screen.findByText('2 on another version')).toBeInTheDocument();
  });

  it('draws the capacity donut with a label and a legend that give the same numbers', async () => {
    board([pool({ total: 5 })], {
      1: [
        agent({ id: 1, name: 'a', busy: true }),
        agent({ id: 2, name: 'b', busy: true }),
        agent({ id: 3, name: 'c' }),
        agent({ id: 4, name: 'd', status: 'offline' }),
        agent({ id: 5, name: 'e', enabled: false }),
      ],
    });
    renderApp('/agents');

    expect(
      await screen.findByRole('img', {
        name: 'Agent capacity for all pools: 5 agents, 2 busy, 1 idle, 1 offline, 1 disabled',
      }),
    ).toBeInTheDocument();
    const legend = within(screen.getByRole('list', { name: 'Agents by state' }));
    expect(legend.getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      'Busy2',
      'Idle1',
      'Offline1',
      'Disabled1',
    ]);
  });

  it('draws one state as a full ring and names the chosen pool', async () => {
    board([pool({ poolId: 1, poolName: 'Linux', total: 2 }), pool({ poolId: 2, poolName: 'Windows' })], {
      1: [agent({ id: 1, name: 'a' }), agent({ id: 2, name: 'b' })],
      2: [agent({ id: 3, name: 'c', busy: true })],
    });
    renderApp('/agents?pool=1');

    expect(
      await screen.findByRole('img', {
        name: 'Agent capacity for Linux: 2 agents, 0 busy, 2 idle, 0 offline, 0 disabled',
      }),
    ).toBeInTheDocument();
  });

  it('says when there are no agents, without a donut', async () => {
    board([pool({ total: 0, online: 0, idle: 0 })], { 1: [] });
    renderApp('/agents');

    expect(await screen.findByText('No agents in any pool.')).toBeInTheDocument();
    expect(screen.getByText('No agents to show.')).toBeInTheDocument();
    expect(screen.queryByRole('img', { name: /^Agent capacity/ })).not.toBeInTheDocument();
  });

  it('marks the capacity Live when the collector is ok', async () => {
    board([pool()], { 1: [agent()] });
    renderApp('/agents');

    // The page's own badge; the header's live-updates indicator (F-026) also says Live.
    expect(await within(screen.getByRole('main')).findByText('Live')).toBeInTheDocument();
  });

  it.each([
    ['late', 'Data as of 6 min ago. Collection is late.'],
    ['failing', 'Data as of 6 min ago. Collection is failing.'],
  ])('warns when the collector is %s and keeps showing the last data', async (state, text) => {
    board([pool()], { 1: [agent({ name: 'still-shown' })] }, [fresh(state, minutesAgo(6))]);
    renderApp('/agents');

    expect(await screen.findByText(text)).toBeInTheDocument();
    expect(await screen.findByText('still-shown')).toBeInTheDocument();
    expect(screen.getByText('Stale')).toBeInTheDocument();
    expect(within(screen.getByRole('main')).queryByText('Live')).not.toBeInTheDocument();
  });

  it('shows when its data was updated, ticking, and warns while collection is late or failing (F-034)', async () => {
    board([pool()], { 1: [agent({ name: 'still-shown' })] }, [fresh('late', minutesAgo(6))]);
    renderApp('/agents');

    const note = await waitForNote();
    expect(note).toHaveTextContent('Updated 6 min ago · collection is late');
    expect(note).toHaveAttribute('data-freshness', 'late');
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
          freshness: [fresh('never', null)],
          pools: [],
        });
      }),
    );
    writeConnectionPreference(connectionId);
    const { user } = renderApp('/agents');

    await within(screen.getByRole('main')).findByText('Not collected yet');
    await user.selectOptions(screen.getByRole('combobox', { name: 'Connection' }), 'Test ADO');

    await waitFor(() => {
      expect(poolRequests.at(-1)).toContain(`connectionId=${otherConnectionId}`);
    });
  });

  it('is accessible with data', async () => {
    board([pool({ total: 2, driftedAgents: 1, offline: 1 }), pool({ poolId: 2, poolName: 'Windows' })], {
      1: [
        agent({ id: 1, name: 'agent-01' }),
        agent({ id: 2, name: 'agent-02', version: '3.229.0', versionDrift: 'older', status: 'offline' }),
      ],
    });
    renderApp('/agents');
    await screen.findByText('agent-02');
    await screen.findByRole('img', { name: /^Agent capacity/ });

    const results = await axe.run(document.body, {
      resultTypes: ['violations'],
      rules: { 'color-contrast': { enabled: false } },
    });

    expect(
      results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical').map((v) => v.id),
    ).toEqual([]);
  });
});

describe('agents by operating system (F-098)', () => {
  function mixed() {
    board([pool({ total: 4 }), pool({ poolId: 2, poolName: 'Windows', total: 2 })], {
      1: [
        agent({ id: 1, name: 'linux-01' }),
        agent({ id: 2, name: 'mac-01', os: 'macos', osDescription: 'Darwin 23.6.0' }),
        agent({ id: 3, name: 'odd-01', os: 'other', osDescription: 'FreeBSD 14.1-RELEASE' }),
        agent({ id: 4, name: 'bare-01', os: 'other', osDescription: null }),
      ],
      2: [
        agent({ id: 5, name: 'win-01', os: 'windows', osDescription: 'Microsoft Windows 10.0.20348' }),
        agent({ id: 6, name: 'win-02', os: 'windows', osDescription: 'Microsoft Windows 10.0.17763' }),
      ],
    });
  }

  it('counts the agents of the pools in view by operating system', async () => {
    mixed();
    const { user } = renderApp('/agents');

    const capacity = await screen.findByRole('region', { name: 'Capacity' });
    expect(await within(capacity).findByText('Windows 2 · Linux 1 · macOS 1 · Other 2')).toBeInTheDocument();
    await user.click(chip(/^Windows/));
    expect(await within(capacity).findByText('Windows 2')).toBeInTheDocument();
  });

  it('shows the operating system of each agent, with its own description as the tooltip', async () => {
    mixed();
    renderApp('/agents');
    await screen.findByText('mac-01');

    const header = within(table()).getByRole('columnheader', { name: /OS/ });
    const osColumn = within(table()).getAllByRole('columnheader').indexOf(header);
    const cellOf = (name: string) => {
      const row = within(table()).getByText(name).closest('tr');
      const cell = row === null ? undefined : within(row).getAllByRole('cell')[osColumn];
      if (cell === undefined) {
        throw new Error(`No OS cell for ${name}`);
      }
      return cell;
    };
    expect(cellOf('mac-01')).toHaveTextContent('macOS');
    expect(within(cellOf('mac-01')).getByText('macOS')).toHaveAttribute('title', 'Darwin 23.6.0');
    expect(cellOf('win-01')).toHaveTextContent('Windows');
    expect(cellOf('odd-01')).toHaveTextContent('Other');
    expect(within(cellOf('odd-01')).getByText('Other')).toHaveAttribute('title', 'FreeBSD 14.1-RELEASE');
    expect(within(cellOf('bare-01')).getByText('Other')).not.toHaveAttribute('title');
  });

  it('shows a description with markup as plain text', async () => {
    board([pool({ total: 1 })], {
      1: [agent({ id: 1, name: 'odd-01', os: 'other', osDescription: '<img src=x onerror=alert(1)>' })],
    });
    renderApp('/agents');
    await screen.findByText('odd-01');

    expect(within(table()).getByText('Other')).toHaveAttribute('title', '<img src=x onerror=alert(1)>');
    expect(document.querySelector('img[src="x"]')).toBeNull();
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

/** A timeline response with the given slices' busy and idle; the rest offline 0 and disabled 0 (F-084). */
function timeline(range: string, values: ({ busy: number; idle: number } | null)[], sliceSeconds = 3_600) {
  const to = Date.parse('2026-11-17T10:00:00Z');
  const from = to - values.length * sliceSeconds * 1000;
  return {
    connectionId,
    range,
    poolId: null,
    sliceSeconds,
    from: new Date(from).toISOString(),
    to: new Date(to).toISOString(),
    asOf: values.some((value) => value !== null) ? new Date(to - 60_000).toISOString() : null,
    slices: values.map((value, i) => ({
      start: new Date(from + i * sliceSeconds * 1000).toISOString(),
      busy: value?.busy ?? null,
      idle: value?.idle ?? null,
      offline: value === null ? null : 0,
      disabled: value === null ? null : 0,
    })),
  };
}

function load(
  agents: {
    agentId: number;
    agentName: string;
    jobs: number;
    busyShare: number | null;
    poolId?: number;
    poolName?: string;
  }[],
  notRecorded = 0,
) {
  return {
    connectionId,
    range: '24h',
    poolId: null,
    from: '2026-11-16T10:00:00Z',
    to: '2026-11-17T10:00:00Z',
    jobs: agents.reduce((total, item) => total + item.jobs, 0) + notRecorded,
    notRecorded,
    agents: agents.map((item) => ({ poolId: 1, poolName: 'Linux', ...item })),
  };
}

function section(name: string) {
  return within(screen.getByRole('region', { name }));
}

describe('agents page history (F-084)', () => {
  it('reads top to bottom: summary, pool chips, capacity beside agents over time, load per agent, then the agents', async () => {
    board([pool()], { 1: [agent({ name: 'agent-01' })] });
    renderApp('/agents');
    await screen.findByText('agent-01');

    const order = [
      screen.getByRole('region', { name: 'All agents on the server' }),
      screen.getByRole('radiogroup', { name: 'Pool' }),
      screen.getByRole('heading', { name: 'Capacity' }),
      screen.getByRole('heading', { name: 'Agents over time' }),
      screen.getByRole('heading', { name: 'Load per agent' }),
      screen.getByRole('heading', { name: 'All agents' }),
    ];
    for (let i = 1; i < order.length; i++) {
      expect(
        nth(order, i - 1).compareDocumentPosition(nth(order, i)) === Node.DOCUMENT_POSITION_FOLLOWING,
      ).toBeTruthy();
    }
  });

  it('sums the whole server in the summary, busy as a share of online, and keeps it when a pool is chosen', async () => {
    board(
      [
        pool({
          poolId: 1,
          poolName: 'Linux',
          total: 10,
          online: 8,
          busy: 6,
          idle: 2,
          offline: 1,
          disabled: 1,
        }),
        pool({
          poolId: 2,
          poolName: 'Windows',
          total: 6,
          online: 4,
          busy: 3,
          idle: 1,
          offline: 2,
          disabled: 0,
        }),
      ],
      { 1: [agent({ name: 'agent-01' })] },
    );
    const { user } = renderApp('/agents');
    await screen.findByText('agent-01');

    const tiles = () =>
      within(screen.getByRole('region', { name: 'All agents on the server' }))
        .getAllByText(/./, { selector: 'span.text-2xl' })
        .map((tile) => tile.textContent);
    expect(tiles()).toEqual(['2', '16', '12', '9', '3', '1']);
    expect(screen.getByText('75% of online')).toBeInTheDocument();
    expect(
      within(screen.getByRole('region', { name: 'All agents on the server' })).getAllByText(/^as of/),
    ).toHaveLength(6);

    await user.click(chip(/^Windows/));
    expect(tiles()).toEqual(['2', '16', '12', '9', '3', '1']);
  });

  it('draws agents over time with a label, and lists every slice as a table', async () => {
    board([pool()], { 1: [agent({ name: 'agent-01' })] });
    server.use(
      http.get('*/api/ops/agents/timeline', () =>
        HttpResponse.json(timeline('24h', [null, { busy: 2.5, idle: 1 }])),
      ),
    );
    const { user } = renderApp('/agents');

    expect(
      await screen.findByRole('img', {
        name: 'Agents over the last 24 hours for all pools, stacked by state; latest: 2.5 busy, 1 idle, 0 offline, 0 disabled',
      }),
    ).toBeInTheDocument();
    await user.click(section('Agents over time').getByRole('button', { name: 'Show as table' }));

    const rows = section('Agents over time').getAllByRole('row').slice(1);
    expect(rows).toHaveLength(2);
    expect(
      within(nth(rows, 0))
        .getAllByRole('cell')
        .slice(1)
        .map((cell) => cell.textContent),
    ).toEqual(['–', '–', '–', '–']);
    expect(
      within(nth(rows, 1))
        .getAllByRole('cell')
        .slice(1)
        .map((cell) => cell.textContent),
    ).toEqual(['2.5', '1', '0', '0']);
  });

  it('says when no agents were collected in the range, and shows loading and errors with a retry', async () => {
    board([pool()], { 1: [agent({ name: 'agent-01' })] });
    let mode: 'slow' | 'fail' | 'empty' = 'slow';
    server.use(
      http.get('*/api/ops/agents/timeline', async ({ request }) => {
        if (mode === 'slow') {
          await delay('infinite');
        }
        return mode === 'fail'
          ? problem(500, 'An error occurred while processing your request.')
          : HttpResponse.json(
              timeline(new URL(request.url).searchParams.get('range') ?? '24h', [null, null]),
            );
      }),
      http.get('*/api/ops/agents/load', async () => {
        if (mode === 'slow') {
          await delay('infinite');
        }
        return mode === 'fail'
          ? problem(500, 'An error occurred while processing your request.')
          : HttpResponse.json(load([]));
      }),
    );
    const view = renderApp('/agents');

    expect(await screen.findByRole('status', { name: 'Loading agents over time' })).toBeInTheDocument();
    expect(screen.getByRole('status', { name: 'Loading load per agent' })).toBeInTheDocument();
    view.unmount();

    mode = 'fail';
    const { user } = renderApp('/agents');
    await screen.findByRole('heading', { name: 'Load per agent' });
    expect(await section('Agents over time').findByRole('alert')).toHaveTextContent(
      'Agents over time could not be loaded.',
    );
    expect(await section('Load per agent').findByRole('alert')).toHaveTextContent(
      'Load per agent could not be loaded.',
    );

    mode = 'empty';
    await user.click(section('Agents over time').getByRole('button', { name: 'Try again' }));
    await user.click(section('Load per agent').getByRole('button', { name: 'Try again' }));
    expect(
      await section('Agents over time').findByText('No agents collected in the last 24 hours.'),
    ).toBeInTheDocument();
    expect(
      await section('Load per agent').findByText('No agents collected in the last 24 hours.'),
    ).toBeInTheDocument();
  });

  it('asks for the chosen pool and range in both history requests', async () => {
    board([pool({ poolId: 1, poolName: 'Linux' }), pool({ poolId: 2, poolName: 'Windows' })], {
      1: [agent({ name: 'agent-01' })],
    });
    const timelineUrls: string[] = [];
    const loadUrls: string[] = [];
    server.use(
      http.get('*/api/ops/agents/timeline', ({ request }) => {
        timelineUrls.push(request.url);
        return HttpResponse.json(timeline(new URL(request.url).searchParams.get('range') ?? '24h', [null]));
      }),
      http.get('*/api/ops/agents/load', ({ request }) => {
        loadUrls.push(request.url);
        return HttpResponse.json({
          ...load([]),
          range: new URL(request.url).searchParams.get('range') ?? '24h',
        });
      }),
    );
    const { user } = renderApp('/agents');
    await screen.findByText('agent-01');
    await waitFor(() => {
      expect(timelineUrls.at(-1)).toContain('range=24h');
    });
    expect(timelineUrls.at(-1)).not.toContain('poolId');
    expect(loadUrls.at(-1)).not.toContain('poolId');

    await user.click(chip(/^Windows/));
    await waitFor(() => {
      expect(timelineUrls.at(-1)).toContain('poolId=2');
    });
    expect(loadUrls.at(-1)).toContain('poolId=2');

    await user.click(section('Agents over time').getByRole('button', { name: '7d' }));
    await waitFor(() => {
      expect(timelineUrls.at(-1)).toContain('range=7d');
    });
    await user.click(section('Load per agent').getByRole('button', { name: '1h' }));
    await waitFor(() => {
      expect(loadUrls.at(-1)).toContain('range=1h');
    });
    expect(loadUrls.at(-1)).toContain('poolId=2');
  });

  it('ranks the busiest agents in a chart, lists every agent as a sortable table, and notes jobs not recorded', async () => {
    board([pool()], { 1: [agent({ name: 'agent-01' })] });
    const many = Array.from({ length: 17 }, (_, i) => ({
      agentId: i + 1,
      agentName: `build-${String(i + 1).padStart(2, '0')}`,
      jobs: 20 - i,
      busyShare: i === 16 ? null : 0.5,
    }));
    server.use(http.get('*/api/ops/agents/load', () => HttpResponse.json(load(many, 4))));
    const { user } = renderApp('/agents');

    const chart = await screen.findByRole('img', {
      name: /^Jobs per agent over the last 24 hours for all pools, the 15 busiest: build-01 20, build-02 19/,
    });
    expect(chart.getAttribute('aria-label')).not.toContain('build-16');
    expect(
      section('Load per agent').getByText(
        /^208 jobs in the last 24 hours; 4 of them ran before AdoPulse recorded/,
      ),
    ).toBeInTheDocument();
    expect(
      section('Load per agent').getByText('The 15 agents with most jobs; Show as table lists all 17.'),
    ).toBeInTheDocument();

    await user.click(section('Load per agent').getByRole('button', { name: 'Show as table' }));
    const table = within(
      section('Load per agent').getByRole('table', { name: 'Jobs and busy share per agent' }),
    );
    expect(table.getAllByRole('row')).toHaveLength(18);
    expect(
      within(nth(table.getAllByRole('row'), 17))
        .getAllByRole('cell')
        .map((cell) => cell.textContent),
    ).toEqual(['build-17', 'Linux', '4', '–']);
    expect(
      within(nth(table.getAllByRole('row'), 1))
        .getAllByRole('cell')
        .map((cell) => cell.textContent),
    ).toEqual(['build-01', 'Linux', '20', '50%']);

    await user.click(table.getByRole('button', { name: /Jobs/ }));
    expect(within(nth(table.getAllByRole('row'), 1)).getAllByRole('cell')[0]).toHaveTextContent('build-17');
  });

  it('is accessible with the history as charts and as tables', async () => {
    board([pool()], { 1: [agent({ name: 'agent-01' })] });
    server.use(
      http.get('*/api/ops/agents/timeline', () => HttpResponse.json(timeline('24h', [{ busy: 1, idle: 0 }]))),
      http.get('*/api/ops/agents/load', () =>
        HttpResponse.json(load([{ agentId: 1, agentName: 'agent-01', jobs: 3, busyShare: 0.25 }])),
      ),
    );
    const { user } = renderApp('/agents');
    await screen.findByRole('img', { name: /^Jobs per agent/ });
    await screen.findByRole('img', { name: /^Agents over the last/ });

    const serious = async () =>
      (
        await axe.run(document.body, {
          resultTypes: ['violations'],
          rules: { 'color-contrast': { enabled: false } },
        })
      ).violations
        .filter((v) => v.impact === 'serious' || v.impact === 'critical')
        .map((v) => v.id);
    expect(await serious()).toEqual([]);

    await user.click(section('Agents over time').getByRole('button', { name: 'Show as table' }));
    await user.click(section('Load per agent').getByRole('button', { name: 'Show as table' }));
    expect(await serious()).toEqual([]);
  });
});

function stateButton(name: RegExp) {
  return within(screen.getByRole('list', { name: 'Agents by state' })).getByRole('button', { name });
}

/** Two pools: Linux has a busy, an idle, an offline, and a disabled agent; Windows one busy and one idle. */
function mixedBoard() {
  return board(
    [
      pool({ poolId: 1, poolName: 'Linux', total: 4, online: 3, busy: 1, idle: 1, offline: 1, disabled: 1 }),
      pool({ poolId: 2, poolName: 'Windows', total: 2, online: 2, busy: 1, idle: 1 }),
    ],
    {
      1: [
        agent({ id: 1, name: 'linux-busy', busy: true }),
        agent({ id: 2, name: 'linux-idle' }),
        agent({ id: 3, name: 'linux-offline', status: 'offline' }),
        // Disabled wins over offline and busy, as on the donut.
        agent({ id: 4, name: 'linux-disabled', enabled: false, status: 'offline', busy: true }),
      ],
      2: [agent({ id: 5, name: 'windows-busy', busy: true }), agent({ id: 6, name: 'windows-idle' })],
    },
  );
}

describe('agents page capacity filter (F-038)', () => {
  it('filters the agents to the chosen state with the donut rule, and clears it when chosen again', async () => {
    mixedBoard();
    const { user } = renderApp('/agents');
    await screen.findByText('linux-busy');

    await user.click(stateButton(/^Busy/));
    expect(rowNames().sort()).toEqual(['linux-busy', 'windows-busy']);
    expect(stateButton(/^Busy/)).toHaveAttribute('aria-pressed', 'true');

    await user.click(stateButton(/^Disabled/));
    expect(rowNames()).toEqual(['linux-disabled']);

    await user.click(stateButton(/^Disabled/));
    expect(rowNames()).toHaveLength(6);
    expect(stateButton(/^Disabled/)).toHaveAttribute('aria-pressed', 'false');
  });

  it('leaves the donut, the summary, and the history unfiltered', async () => {
    mixedBoard();
    const timelineUrls: string[] = [];
    server.use(
      http.get('*/api/ops/agents/timeline', ({ request }) => {
        timelineUrls.push(request.url);
        return HttpResponse.json(timeline('24h', [null]));
      }),
    );
    const { user } = renderApp('/agents');
    const donut = 'Agent capacity for all pools: 6 agents, 2 busy, 2 idle, 1 offline, 1 disabled';
    await screen.findByRole('img', { name: donut });
    const requests = timelineUrls.length;

    await user.click(stateButton(/^Idle/));

    expect(screen.getByRole('img', { name: donut })).toBeInTheDocument();
    expect(stateButton(/^Busy/)).toHaveTextContent('2');
    expect(
      within(screen.getByRole('region', { name: 'All agents on the server' })).getAllByText('6'),
    ).not.toHaveLength(0);
    expect(timelineUrls.slice(requests).every((url) => !url.includes('state'))).toBe(true);
  });

  it('combines with the pool and the name filter, and keeps the state when the pool changes', async () => {
    mixedBoard();
    const { user } = renderApp('/agents');
    await screen.findByText('linux-busy');

    await user.click(stateButton(/^Busy/));
    await user.click(chip(/^Windows/));
    expect(rowNames()).toEqual(['windows-busy']);
    expect(stateButton(/^Busy/)).toHaveAttribute('aria-pressed', 'true');

    await user.click(chip(/^All/));
    await user.type(screen.getByLabelText('Filter agents by name'), 'linux');
    expect(rowNames()).toEqual(['linux-busy']);
  });

  it('goes back to the first page when the state changes', async () => {
    const many = Array.from({ length: 60 }, (_, index) =>
      agent({ id: index + 1, name: `agent-${String(index + 1).padStart(2, '0')}`, busy: index < 30 }),
    );
    board([pool({ total: 60 })], { 1: many });
    const { user } = renderApp('/agents');
    await screen.findByText('agent-01');

    await user.click(stateButton(/^Busy/));
    await user.click(screen.getByRole('button', { name: 'Next' }));
    expect(rowNames()[0]).toBe('agent-26');

    await user.click(stateButton(/^Idle/));
    expect(rowNames()[0]).toBe('agent-31');
    expect(screen.getByText('1–25 of 30')).toBeInTheDocument();
  });

  it('keeps the state in the address with the pool, reads it back, and ignores an unknown one', async () => {
    mixedBoard();
    const first = renderApp('/agents?pool=1');
    await screen.findByText('linux-busy');

    await first.user.click(stateButton(/^Offline/));
    await waitFor(() => {
      expect(first.router.state.location.search).toBe('?pool=1&state=offline');
    });
    first.unmount();

    const second = renderApp('/agents?pool=1&state=offline');
    await screen.findByText('linux-offline');
    expect(rowNames()).toEqual(['linux-offline']);
    second.unmount();

    renderApp('/agents?state=sleeping');
    await screen.findByText('linux-busy');
    expect(rowNames()).toHaveLength(6);
    expect(stateButton(/^Busy/)).toHaveAttribute('aria-pressed', 'false');
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('names the state in the heading with a clear button, and says when no agent is in it', async () => {
    mixedBoard();
    const { user } = renderApp('/agents');
    await screen.findByText('linux-busy');

    await user.click(stateButton(/^Busy/));
    expect(screen.getByRole('heading', { name: 'Busy agents in all pools' })).toBeInTheDocument();
    await user.click(chip(/^Linux/));
    expect(screen.getByRole('heading', { name: 'Busy agents in Linux' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Clear the state filter' }));
    expect(screen.getByRole('heading', { name: 'Linux agents' })).toBeInTheDocument();
    expect(rowNames()).toHaveLength(4);

    await user.click(chip(/^Windows/));
    await user.click(stateButton(/^Offline/));
    expect(screen.getByText('No offline agents in this pool.')).toBeInTheDocument();
  });

  it('says when no agent in any pool is in the state', async () => {
    board([pool({ total: 1 })], { 1: [agent({ name: 'only-idle' })] });
    const { user } = renderApp('/agents');
    await screen.findByText('only-idle');

    await user.click(stateButton(/^Disabled/));

    expect(screen.getByText('No disabled agents in any pool.')).toBeInTheDocument();
    expect(screen.queryByRole('table', { name: /agents/i })).not.toBeInTheDocument();
  });

  it('is usable by keyboard and accessible while filtered', async () => {
    mixedBoard();
    const { user } = renderApp('/agents');
    await screen.findByText('linux-busy');

    stateButton(/^Busy/).focus();
    await user.keyboard('{Enter}');
    expect(rowNames().sort()).toEqual(['linux-busy', 'windows-busy']);
    await user.tab();
    expect(stateButton(/^Idle/)).toHaveFocus();
    await user.keyboard(' ');
    expect(rowNames().sort()).toEqual(['linux-idle', 'windows-idle']);

    const results = await axe.run(document.body, {
      resultTypes: ['violations'],
      rules: { 'color-contrast': { enabled: false } },
    });
    expect(
      results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical').map((v) => v.id),
    ).toEqual([]);
  });
});
