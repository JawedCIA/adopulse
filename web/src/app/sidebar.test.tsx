import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { beforeEach, describe, expect, it } from 'vitest';

import {
  clearSidebarCollapsed,
  readSidebarCollapsed,
  writeSidebarCollapsed,
  writeThemePreference,
  type ThemePreference,
} from '@/lib/preferences';
import { setViewportWidth } from '@/test/match-media';
import { notCollectedOverview, problem, server } from '@/test/msw';
import { renderApp } from '@/test/render-app';

import { badgeText } from './sidebar';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';

function withConnection() {
  server.use(
    http.get('*/api/connections', () => HttpResponse.json([{ id: connectionId, name: 'Prod ADO' }])),
  );
}

function overviewWith(counts: {
  offline?: number;
  queued?: number;
  failed?: number;
  status?: 'ready' | 'notCollected';
}) {
  const body = notCollectedOverview(connectionId);
  const status = counts.status ?? 'ready';
  return {
    ...body,
    agents: {
      ...body.agents,
      status,
      asOf: '2026-11-24T09:00:00Z',
      online: 10,
      offline: counts.offline ?? 0,
    },
    queue: { ...body.queue, status, asOf: '2026-11-24T09:00:00Z', queued: counts.queued ?? 0 },
    results: { ...body.results, status, asOf: '2026-11-24T09:00:00Z', failedLastHour: counts.failed ?? 0 },
  };
}

function serveCounts(counts: Parameters<typeof overviewWith>[0], openAlerts = 0) {
  withConnection();
  server.use(
    http.get('*/api/ops/overview', () => HttpResponse.json(overviewWith(counts))),
    http.get('*/api/alerts', () =>
      HttpResponse.json({
        connectionId,
        days: 7,
        open: openAlerts,
        acknowledged: 0,
        droppedLastDay: 0,
        alerts: [],
      }),
    ),
  );
}

function nav() {
  return screen.getByRole('navigation', { name: 'Main' });
}

describe('sidebar', () => {
  beforeEach(() => {
    clearSidebarCollapsed();
    setViewportWidth(1280);
  });

  it('starts expanded on a wide screen, with every area named and visible', () => {
    renderApp('/');

    expect(screen.getByRole('button', { name: 'Collapse the sidebar' })).toHaveAttribute(
      'aria-expanded',
      'true',
    );
    expect(within(nav()).getByText('Agents')).toBeInTheDocument();
  });

  it('collapses to an icon rail with its button and keeps every name for screen readers', async () => {
    const { user } = renderApp('/');

    await user.click(screen.getByRole('button', { name: 'Collapse the sidebar' }));

    expect(screen.getByRole('button', { name: 'Expand the sidebar' })).toHaveAttribute(
      'aria-expanded',
      'false',
    );
    expect(within(nav()).queryByText('Agents')).toBeNull();
    expect(within(nav()).getByRole('link', { name: 'Agents' })).toHaveAttribute('href', '/agents');
    expect(readSidebarCollapsed()).toBe(true);
  });

  it('toggles with Ctrl+B and Cmd+B, but not while typing in a field', async () => {
    const { user } = renderApp('/');

    await user.keyboard('{Control>}b{/Control}');
    expect(screen.getByRole('button', { name: 'Expand the sidebar' })).toBeInTheDocument();
    await user.keyboard('{Meta>}b{/Meta}');
    expect(screen.getByRole('button', { name: 'Collapse the sidebar' })).toBeInTheDocument();

    const field = document.createElement('input');
    document.body.append(field);
    field.focus();
    await user.keyboard('{Control>}b{/Control}');
    field.remove();
    expect(screen.getByRole('button', { name: 'Collapse the sidebar' })).toBeInTheDocument();
  });

  it('remembers the choice in this browser', async () => {
    const { user, unmount } = renderApp('/');
    await user.click(screen.getByRole('button', { name: 'Collapse the sidebar' }));
    unmount();

    renderApp('/');

    expect(screen.getByRole('button', { name: 'Expand the sidebar' })).toBeInTheDocument();
  });

  it('starts as the rail below 768 px unless the viewer expanded it before', () => {
    setViewportWidth(500);
    const { unmount } = renderApp('/');
    expect(screen.getByRole('button', { name: 'Expand the sidebar' })).toBeInTheDocument();
    unmount();

    writeSidebarCollapsed(false);
    renderApp('/');
    expect(screen.getByRole('button', { name: 'Collapse the sidebar' })).toBeInTheDocument();
  });

  it('shows each item name beside the rail on hover and on keyboard focus, and Escape hides it', async () => {
    writeSidebarCollapsed(true);
    const { user } = renderApp('/');
    const agents = within(nav()).getByRole('link', { name: 'Agents' });

    await user.hover(agents);
    expect(screen.getByRole('tooltip', { hidden: true })).toHaveTextContent('Agents');
    await user.unhover(agents);
    expect(screen.queryByRole('tooltip', { hidden: true })).toBeNull();

    act(() => {
      agents.focus();
    });
    expect(screen.getByRole('tooltip', { hidden: true })).toHaveTextContent('Agents');
    fireEvent.keyDown(agents, { key: 'Escape' });
    expect(screen.queryByRole('tooltip', { hidden: true })).toBeNull();
  });

  it('marks the active area with more than color: a bright pill expanded, a bubble with a tab in the rail', async () => {
    const { user } = renderApp('/agents');

    const agents = within(nav()).getByRole('link', { name: 'Agents' });
    expect(agents).toHaveAttribute('aria-current', 'page');
    expect(agents).toHaveClass('font-semibold');
    await user.click(screen.getByRole('button', { name: 'Collapse the sidebar' }));

    const bubble = within(nav()).getByRole('link', { name: 'Agents' });
    expect(bubble).toHaveClass('rounded-full');
    expect(bubble.querySelector('[data-active-tab]')).not.toBeNull();
    expect(within(nav()).getByRole('link', { name: 'Queue' }).querySelector('[data-active-tab]')).toBeNull();
  });

  it('keeps Administration apart at the bottom, after the page groups', () => {
    renderApp('/');

    const lists = within(nav()).getAllByRole('list');
    expect(lists.map((list) => list.getAttribute('aria-labelledby'))).toEqual([
      'nav-Operations',
      'nav-Insights',
      'nav-Administration',
    ]);
    const [, , administration] = lists as [HTMLElement, HTMLElement, HTMLElement];
    expect(within(administration).getByRole('link', { name: 'Settings' })).toBeInTheDocument();
  });

  it('counts offline agents, queued jobs, failed runs, and open alerts, as part of each link name', async () => {
    serveCounts({ offline: 3, queued: 120, failed: 4 }, 2);
    renderApp('/settings');

    expect(await within(nav()).findByRole('link', { name: 'Agents, 3 offline' })).toBeInTheDocument();
    expect(within(nav()).getByRole('link', { name: 'Queue, 120 queued' })).toHaveTextContent('99+');
    expect(
      within(nav()).getByRole('link', { name: 'Failures, 4 failed in the last hour' }),
    ).toHaveTextContent('4');
    expect(await within(nav()).findByRole('link', { name: 'Alerts, 2 open' })).toBeInTheDocument();
  });

  it('counts each pool and agent once for a two-collection connection, as the Overview gives them (F-081)', async () => {
    serveCounts({ offline: 3, queued: 2 });
    server.use(
      http.get('*/api/connections', () =>
        HttpResponse.json([
          { id: connectionId, name: 'Prod ADO', collections: ['DefaultCollection', 'Archive'] },
        ]),
      ),
      http.get('*/api/ops/overview', () =>
        HttpResponse.json({
          ...overviewWith({ offline: 3, queued: 2 }),
          freshness: [
            { collection: 'DefaultCollection', asOf: '2026-11-24T09:00:00Z', collectorState: 'ok' },
            { collection: 'Archive', asOf: '2026-11-24T09:00:00Z', collectorState: 'ok' },
          ],
        }),
      ),
    );
    renderApp('/settings');

    expect(await within(nav()).findByRole('link', { name: 'Agents, 3 offline' })).toHaveTextContent('3');
    expect(within(nav()).getByRole('link', { name: 'Queue, 2 queued' })).toHaveTextContent('2');
  });

  it('shows no badge at zero, before the data is collected, while loading, or on an error', async () => {
    // Alerts loads beside the Overview: its badge shows both have answered before anything is checked.
    serveCounts({ offline: 0, queued: 0, failed: 0 }, 1);
    const { unmount } = renderApp('/settings');
    await within(nav()).findByRole('link', { name: 'Alerts, 1 open' });
    await waitFor(() => {
      expect(within(nav()).getByRole('link', { name: 'Agents' })).toBeInTheDocument();
    });
    expect(within(nav()).getByRole('link', { name: 'Queue' })).toBeInTheDocument();
    expect(within(nav()).queryByText('0')).toBeNull();
    unmount();

    // Collected for the queue but not for the agents: only the queue counts.
    withConnection();
    server.use(
      http.get('*/api/ops/overview', () => {
        const body = overviewWith({ offline: 5, queued: 2 });
        return HttpResponse.json({ ...body, agents: { ...body.agents, status: 'notCollected' } });
      }),
    );
    const notCollected = renderApp('/settings');
    expect(await within(nav()).findByRole('link', { name: 'Queue, 2 queued' })).toBeInTheDocument();
    expect(within(nav()).getByRole('link', { name: 'Agents' })).toBeInTheDocument();
    notCollected.unmount();

    withConnection();
    server.use(
      http.get('*/api/ops/overview', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
      http.get('*/api/alerts', () => problem(500, 'Server error')),
    );
    renderApp('/settings');
    expect(within(nav()).getByRole('link', { name: 'Agents' })).toBeInTheDocument();
    expect(within(nav()).getByRole('link', { name: 'Alerts' })).toBeInTheDocument();
  });

  it('writes counts above 99 as 99+', () => {
    expect([badgeText(1), badgeText(99), badgeText(100), badgeText(5000)]).toEqual(['1', '99', '99+', '99+']);
  });

  it.each<ThemePreference>(['light', 'dark'])(
    'has no serious accessibility violations as a rail with badges in the %s theme',
    async (theme) => {
      writeThemePreference(theme);
      writeSidebarCollapsed(true);
      serveCounts({ offline: 3, queued: 2, failed: 1 }, 1);
      renderApp('/settings');
      await within(nav()).findByRole('link', { name: 'Agents, 3 offline' });

      const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
      expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
    },
  );
});
