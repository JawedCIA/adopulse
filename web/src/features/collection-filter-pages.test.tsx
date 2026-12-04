import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';

import { notCollectedTitle } from '@/components/collection-filter';
import { writeThemePreference, type ThemePreference } from '@/lib/preferences';
import { problem, server } from '@/test/msw';
import { renderApp } from '@/test/render-app';

/**
 * F-077: every page with collection-bound data shows a Collection filter and sends the choice to its API, the
 * Overview stays a whole-server view, and the states with a collection chosen. Agents and Queue are not here:
 * agent pools belong to the server, so those pages have no filter (F-081).
 */
const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';

const pages = [
  ['/pipelines', '/api/ops/runs/running'],
  ['/failures', '/api/ops/runs/failed'],
  ['/work-items', '/api/insights/work-items'],
  ['/tests', '/api/insights/tests'],
  ['/pull-requests', '/api/insights/pull-requests'],
  ['/attachments', '/api/insights/attachments'],
  ['/trends', '/api/insights/dora'],
  ['/environments', '/api/insights/environments'],
  ['/tasks', '/api/ops/tasks'],
  ['/usage', '/api/usage'],
  ['/access', '/api/admin/access/projects'],
  ['/platform', '/api/platform/health'],
] as const;

let requests: URL[] = [];
const record = ({ request }: { request: Request }) => {
  requests.push(new URL(request.url));
};

function withCollections(collections = ['DefaultCollection', 'Archive']) {
  server.use(
    http.get('*/api/connections', () =>
      HttpResponse.json([{ id: connectionId, name: 'Prod ADO', collections }]),
    ),
  );
}

/** Work items not collected yet in Archive: the page's empty state names the collection. */
function nothingInArchive() {
  server.use(
    http.get('*/api/insights/work-items', () =>
      HttpResponse.json({
        connectionId,
        freshness: [{ collection: 'Archive', asOf: null, collectorState: 'never' }],
        projectNames: [],
        total: 0,
        complete: true,
        scanned: 0,
        source: 'mixed',
        categories: [],
        projects: [],
      }),
    ),
  );
}

function sent(endpoint: string): URL[] {
  return requests.filter((url) => url.pathname === endpoint);
}

describe('collection filter on the pages (F-077)', () => {
  beforeEach(() => {
    requests = [];
    server.events.on('request:start', record);
  });
  afterEach(() => {
    server.events.removeListener('request:start', record);
  });

  it.each(pages)('%s shows the filter and asks its API for the chosen collection', async (path, endpoint) => {
    withCollections();
    renderApp(`${path}?collection=Archive`);

    const header = (await screen.findByRole('heading', { level: 1 })).closest('header');
    if (header === null) {
      throw new Error('no page header');
    }
    expect(await within(header).findByRole('combobox', { name: 'Collection' })).toHaveDisplayValue('Archive');
    await waitFor(() => {
      expect(sent(endpoint).some((url) => url.searchParams.get('collection') === 'Archive')).toBe(true);
    });
  });

  it.each(pages.filter(([path]) => path !== '/access'))(
    '%s asks for every collection by default',
    async (path, endpoint) => {
      withCollections();
      renderApp(path);

      await waitFor(() => {
        expect(sent(endpoint).length).toBeGreaterThan(0);
      });
      expect(sent(endpoint).every((url) => !url.searchParams.has('collection'))).toBe(true);
    },
  );

  it('leaves the Overview a whole-server view, with no Collection filter', async () => {
    withCollections();
    renderApp('/?collection=Archive');

    await waitFor(() => {
      expect(sent('/api/ops/overview').length).toBeGreaterThan(0);
    });
    expect(screen.queryByRole('combobox', { name: 'Collection' })).toBeNull();
    expect(sent('/api/ops/overview').every((url) => !url.searchParams.has('collection'))).toBe(true);
  });

  it.each([
    ['/agents', '/api/ops/pools'],
    ['/queue', '/api/ops/queue'],
  ])('%s has no Collection filter and never asks for one collection (F-081)', async (path, endpoint) => {
    withCollections();
    renderApp(`${path}?collection=Archive`);

    await waitFor(() => {
      expect(sent(endpoint).length).toBeGreaterThan(0);
    });
    expect(screen.queryByRole('combobox', { name: 'Collection' })).toBeNull();
    expect(sent(endpoint).every((url) => !url.searchParams.has('collection'))).toBe(true);
  });

  it('keeps the choice to its page: another page starts on all collections', async () => {
    withCollections();
    const { user } = renderApp('/failures?collection=Archive');
    await screen.findByRole('combobox', { name: 'Collection' });

    await user.click(
      within(screen.getByRole('navigation', { name: 'Main' })).getByRole('link', { name: /^Tests/ }),
    );

    expect(await screen.findByRole('combobox', { name: 'Collection' })).toHaveDisplayValue('All collections');
  });

  it('names the chosen collection when nothing has been collected there yet', async () => {
    withCollections();
    nothingInArchive();
    renderApp('/work-items?collection=Archive');

    expect(
      await within(screen.getByRole('main')).findByText(notCollectedTitle('Archive')),
    ).toBeInTheDocument();
    expect(notCollectedTitle('Archive')).toBe('Nothing collected for Archive yet');
    expect(notCollectedTitle('')).toBe('Not collected yet');
    expect(notCollectedTitle('Archive', 'checked')).toBe('Nothing checked for Archive yet');
  });

  it('shows loading, then an error, with a collection chosen', async () => {
    withCollections();
    let fail = false;
    server.use(
      http.get('*/api/ops/runs/failed', async () => {
        if (!fail) {
          await delay('infinite');
        }
        return problem(500, 'Server error');
      }),
    );
    const first = renderApp('/failures?collection=Archive');
    expect(await screen.findByRole('status', { name: /Loading/ })).toBeInTheDocument();
    first.unmount();

    fail = true;
    renderApp('/failures?collection=Archive');
    expect(await screen.findByRole('alert')).toBeInTheDocument();
    expect(screen.getByRole('combobox', { name: 'Collection' })).toHaveDisplayValue('Archive');
  });

  it.each<ThemePreference>(['light', 'dark'])(
    'has no serious accessibility violations with a collection chosen in the %s theme',
    async (theme) => {
      writeThemePreference(theme);
      withCollections();
      nothingInArchive();
      renderApp('/work-items?collection=Archive');
      await within(screen.getByRole('main')).findByText(notCollectedTitle('Archive'));

      const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
      expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
    },
  );
});
