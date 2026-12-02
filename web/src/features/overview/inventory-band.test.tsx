import { QueryClientProvider } from '@tanstack/react-query';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { MemoryRouter, useLocation } from 'react-router';
import { describe, expect, it } from 'vitest';

import { inventoryHelp } from '@/features/help/help-text';
import { notCollectedInventory, problem, server } from '@/test/msw';
import { testQueryClient } from '@/test/render-app';

import { InventoryBand } from './inventory-band';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';
const asOf = new Date(Date.now() - 60_000).toISOString();
const ready = (value: number, since: string | null = null) => ({ status: 'ready', asOf, value, since });
const none = { status: 'notCollected', asOf: null, value: null, since: null };

function counts(scale: number) {
  return {
    teamProjects: ready(10 * scale),
    activeTeamProjects: ready(6 * scale),
    buildPipelines: ready(40 * scale),
    releasePipelines: ready(5 * scale),
    repositories: ready(30 * scale),
    workItems: ready(70_000 * scale),
    testCases: ready(800 * scale),
    pipelineRuns30d: ready(9_000 * scale, new Date(Date.UTC(2026, 10, 24)).toISOString()),
    pullRequestsMerged30d: ready(400 * scale),
    testRuns30d: ready(1_200 * scale),
    testPassRate30d: 0.965,
    activeUsers30d: ready(150 * scale),
    deployments30d: ready(320 * scale),
  };
}

function inventory() {
  return {
    connectionId,
    collections: 2,
    collectionsAnswering: 2,
    activeCommitThreshold: 5,
    totals: {
      ...counts(2),
      testCases: { status: 'notPermitted', asOf: null, value: null, since: null },
      deployments30d: none,
      pools: ready(3),
      agents: ready(224),
      agentsOnline: ready(210),
    },
    byCollection: [
      { collection: 'DefaultCollection', answering: true, counts: counts(1) },
      { collection: 'Archive', answering: false, counts: counts(1) },
    ],
  };
}

/** The address, for the sort kept there (F-080). */
function Address() {
  return <span data-testid="address">{useLocation().search}</span>;
}

function renderBand(body: object = inventory()) {
  server.use(
    http.get('*/api/ops/overview/inventory', () => HttpResponse.json(body as Record<string, unknown>)),
  );
  render(
    <QueryClientProvider client={testQueryClient()}>
      <MemoryRouter>
        <InventoryBand connectionId={connectionId} />
        <Address />
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

const tile = (label: string) => {
  const link = screen.getAllByRole('link').find((candidate) => candidate.textContent.includes(label));
  if (link === undefined) {
    throw new Error(`no tile ${label}`);
  }
  return link;
};

describe('inventory band (F-076)', () => {
  it('shows the whole server’s figures, each with its note, linking to its page', async () => {
    renderBand();

    await screen.findByRole('link', { name: /Collections/ });
    expect(tile('Collections')).toHaveTextContent('2 answering');
    expect(tile('Collections')).toHaveAttribute('href', '/platform');
    expect(tile('Team projects')).toHaveTextContent('12 active in 6 months');
    expect(tile('Agents')).toHaveTextContent('210 online · 3 pools');
    expect(tile('Agents')).toHaveAttribute('href', '/agents');
    expect(tile('Pipelines')).toHaveTextContent('80 build · 10 release');
    expect(tile('Test runs (30 days)')).toHaveTextContent('96.5% passed');
    expect(tile('Work items')).toHaveAttribute('href', '/work-items');
  });

  it('gives screen readers the final number while the visible one counts up', async () => {
    renderBand();

    await screen.findByRole('link', { name: /Collections/ });
    const agents = tile('Agents');
    expect(within(agents).getByText('224', { selector: '.sr-only' })).toBeInTheDocument();
  });

  it('says when a figure is not collected yet or not permitted, never showing a number', async () => {
    renderBand();

    await screen.findByRole('link', { name: /Collections/ });
    expect(tile('Deployments (30 days)')).toHaveTextContent('–Not collected yet');
    expect(tile('Test cases')).toHaveTextContent('–Not permitted for this connection');
  });

  it('says since when a 30-day figure has data, while collection started inside the window', async () => {
    renderBand();

    await screen.findByRole('link', { name: /Collections/ });
    expect(tile('Pipeline runs (30 days)')).toHaveTextContent(/Since (24 Nov|Nov 24), when collection began/);
  });

  it('explains every tile with a help tip, the active threshold included', async () => {
    renderBand();

    await screen.findByRole('link', { name: /Collections/ });
    expect(
      screen.getByRole('button', { name: `About ${inventoryHelp.agents.name}` }),
    ).toHaveAccessibleDescription(inventoryHelp.agents.text);
    expect(screen.getByRole('button', { name: 'About Team projects' })).toHaveAccessibleDescription(
      /The number is now 5\.$/,
    );
    expect(screen.getAllByRole('button', { name: /^About / })).toHaveLength(12);
  });

  it('folds the counts per collection away until asked for', async () => {
    const user = userEvent.setup();
    renderBand();

    const toggle = await screen.findByRole('button', { name: 'By collection' });
    expect(toggle).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByRole('table')).toBeNull();
    await user.click(toggle);

    const table = screen.getByRole('table', { name: 'Inventory by collection' });
    const rows = within(table).getAllByRole('row').slice(1);
    expect(rows.map((row) => within(row).getByRole('rowheader').textContent)).toEqual([
      'DefaultCollection',
      'Archive(not answering)',
    ]);
    const [first] = rows;
    if (first === undefined) {
      throw new Error('no rows');
    }
    expect(within(first).getAllByRole('cell')[0]).toHaveTextContent('10');
  });

  it('sorts its collections by a column, kept in the address (F-080)', async () => {
    const user = userEvent.setup();
    renderBand();

    await user.click(await screen.findByRole('button', { name: 'By collection' }));
    const table = screen.getByRole('table', { name: 'Inventory by collection' });
    const names = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getByRole('rowheader').textContent);
    expect(names()).toEqual(['DefaultCollection', 'Archive(not answering)']);

    await user.click(within(table).getByRole('button', { name: 'Collection' }));

    expect(names()).toEqual(['Archive(not answering)', 'DefaultCollection']);
    expect(screen.getByTestId('address')).toHaveTextContent('sort.by-collection=collection%3Aasc');
  });

  it('shows no By collection table for a single collection', async () => {
    renderBand({ ...inventory(), byCollection: [inventory().byCollection[0]] });

    await screen.findByRole('link', { name: /Collections/ });
    expect(screen.queryByRole('button', { name: 'By collection' })).toBeNull();
  });

  it('shows placeholders while loading', async () => {
    server.use(
      http.get('*/api/ops/overview/inventory', async () => {
        await delay('infinite');
        return HttpResponse.json(notCollectedInventory(connectionId));
      }),
    );
    render(
      <QueryClientProvider client={testQueryClient()}>
        <MemoryRouter>
          <InventoryBand connectionId={connectionId} />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByRole('region', { name: 'Platform inventory' })).toHaveAttribute(
      'aria-busy',
      'true',
    );
  });

  it('says when the inventory could not be loaded', async () => {
    renderBand();
    server.use(http.get('*/api/ops/overview/inventory', () => problem(500, 'Server error')));
    render(
      <QueryClientProvider client={testQueryClient()}>
        <MemoryRouter>
          <InventoryBand connectionId={connectionId} />
        </MemoryRouter>
      </QueryClientProvider>,
    );

    expect(await screen.findByRole('alert', {}, { timeout: 4000 })).toHaveTextContent(
      'The platform inventory could not be loaded',
    );
  });

  it.each(['light', 'dark'])('has no serious accessibility violations in the %s theme', async (theme) => {
    document.documentElement.classList.toggle('dark', theme === 'dark');
    const user = userEvent.setup();
    renderBand();
    await user.click(await screen.findByRole('button', { name: 'By collection' }));

    const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
    expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
    document.documentElement.classList.remove('dark');
  });
});
