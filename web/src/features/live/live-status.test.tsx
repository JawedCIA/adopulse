import { QueryClientProvider } from '@tanstack/react-query';
import { act, fireEvent, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import type { CollectorJobStatus } from '@/features/collector/api';
import { SelectedConnectionProvider } from '@/features/connections/selected-connection';
import { writeThemePreference, type ThemePreference } from '@/lib/preferences';
import { fakeConnections, type FakeHubConnection } from '@/test/fake-signalr';
import { problem, server } from '@/test/msw';
import { renderApp, testQueryClient } from '@/test/render-app';

import { headerStateOf, LiveStatus, LiveStatusView, type HeaderState } from './live-status';

const id = '11111111-1111-4111-8111-111111111111';
const otherId = '22222222-2222-4222-8222-222222222222';

/** A server-wide job (agents, queue) has no collection, as the API sends it (F-081); others are DefaultCollection's. */
function job(overrides: Partial<CollectorJobStatus> = {}): CollectorJobStatus {
  const name = overrides.job ?? 'agents';
  return {
    profileId: id,
    profileName: 'Local mock',
    collection: name === 'agents' || name === 'queue' ? null : 'DefaultCollection',
    job: name,
    intervalSeconds: 30,
    lastStartedAt: new Date(Date.now() - 20_000).toISOString(),
    lastFinishedAt: new Date(Date.now() - 12_000).toISOString(),
    lastSuccessAt: new Date(Date.now() - 12_000).toISOString(),
    lastOutcome: 'Succeeded',
    lastError: null,
    itemCount: 3,
    lagSeconds: 12,
    state: 'ok',
    overlapSkips: 0,
    ...overrides,
  };
}

function serveJobs(jobs: CollectorJobStatus[]) {
  server.use(http.get('*/api/collector/status', () => HttpResponse.json(jobs)));
}

function renderStatus(connections: { id: string; name: string }[] = [{ id, name: 'Local mock' }]) {
  server.use(http.get('*/api/connections', () => HttpResponse.json(connections)));
  const queryClient = testQueryClient();
  render(
    <QueryClientProvider client={queryClient}>
      <SelectedConnectionProvider>
        <LiveStatus />
      </SelectedConnectionProvider>
    </QueryClientProvider>,
  );
  return queryClient;
}

function hub(): FakeHubConnection {
  const connection = fakeConnections.at(-1);
  if (connection === undefined) {
    throw new Error('no hub connection was built');
  }
  return connection;
}

const pill = () => within(screen.getByRole('status')).getByRole('button');

describe('live status indicator (F-026)', () => {
  it.each([
    ['live', 'Live', 'motion-safe:animate-ping'],
    ['reconnecting', 'Reconnecting…', 'motion-safe:animate-spin'],
    ['checking', 'Checking…', 'motion-safe:animate-spin'],
    ['failing', 'Failing', 'motion-safe:animate-pulse'],
    ['late', 'Late', null],
    ['notCollected', 'Not collected yet', null],
    ['unknown', 'Status unknown', null],
  ] as const)('shows %s as an icon and words', (state, words, animation) => {
    render(<LiveStatusView state={state} />);

    const status = screen.getByRole('status');
    expect(status).toHaveTextContent(words);
    expect(status.querySelector('svg')).not.toBeNull();
    const animated = status.querySelector('[class*="animate-"]');
    if (animation === null) {
      expect(animated).toBeNull();
    } else {
      expect(animated).toHaveClass(animation);
      // Never animated outside motion-safe.
      expect(animated?.getAttribute('class')).not.toMatch(/(^|\s)animate-/);
    }
  });

  it('is hidden, and connects nowhere, while no connection exists', async () => {
    renderStatus([]);

    await act(() => Promise.resolve());

    expect(screen.queryByRole('status')).not.toBeInTheDocument();
    expect(fakeConnections.every((connection) => connection.start.mock.calls.length === 0)).toBe(true);
  });

  it('joins the chosen connection and shows Live, then Reconnecting… when the connection drops', async () => {
    serveJobs([job()]);
    renderStatus();

    expect(await screen.findByText('Live')).toBeInTheDocument();
    expect(hub().invoke).toHaveBeenCalledWith('Join', id);

    act(() => {
      hub().dropConnection();
    });
    expect(screen.getByRole('status')).toHaveTextContent('Reconnecting…');

    // Past the quick retries it still says so: the live connection is down, and pages poll meanwhile (F-034).
    act(() => {
      hub().retryPolicy?.nextRetryDelayInMilliseconds({ previousRetryCount: 3 });
    });
    expect(screen.getByRole('status')).toHaveTextContent('Reconnecting…');
    fireEvent.mouseEnter(pill());
    expect(screen.getByRole('tooltip')).toHaveTextContent(
      'Live updates: not connected; pages refresh on their own timers.',
    );
  });

  it('refetches the queries a finished run fed when a change arrives', async () => {
    serveJobs([job()]);
    const queryClient = renderStatus();
    await screen.findByText('Live');
    queryClient.setQueryData(['ops', 'all-agents', id], []);
    queryClient.setQueryData(['insights', 'work-items', id, null], {});

    await act(async () => {
      hub().emit('dataChanged', {
        connectionId: id,
        // A server-wide run names no collection (F-081).
        collection: null,
        job: 'agents',
        finishedAt: '2026-11-24T09:00:00Z',
      });
      await Promise.resolve();
    });

    expect(queryClient.getQueryState(['ops', 'all-agents', id])?.isInvalidated).toBe(true);
    expect(queryClient.getQueryState(['insights', 'work-items', id, null])?.isInvalidated).toBe(false);
  });

  it('sits in the app header', async () => {
    serveJobs([job()]);
    server.use(http.get('*/api/connections', () => HttpResponse.json([{ id, name: 'Local mock' }])));

    renderApp('/settings');

    const selector = await screen.findByRole('combobox', { name: 'Connection' });
    const header = selector.closest('header');
    if (header === null) {
      throw new Error('the connection selector is not in a header');
    }
    expect(await within(header).findByText('Live')).toBeInTheDocument();
  });
});

describe('header status (F-034)', () => {
  it('puts the most important problem first, and says Live only when collection is on time and connected', () => {
    const ok = { state: 'ok' } as const;
    const of = (
      states: CollectorJobStatus['state'][],
      live: Parameters<typeof headerStateOf>[0]['live'] = 'live',
    ) => headerStateOf({ jobs: states.map((state) => ({ state })), error: false, live });

    expect(headerStateOf({ jobs: [ok], error: true, live: 'live' })).toBe<HeaderState>('unknown');
    expect(headerStateOf({ jobs: undefined, error: false, live: 'live' })).toBe<HeaderState>('checking');
    expect(of([])).toBe<HeaderState>('notCollected');
    expect(of(['never', 'never'])).toBe<HeaderState>('notCollected');
    expect(of(['ok', 'late', 'failing'], 'reconnecting')).toBe<HeaderState>('failing');
    expect(of(['ok', 'late'], 'reconnecting')).toBe<HeaderState>('late');
    expect(of(['ok', 'skipped'], 'connecting')).toBe<HeaderState>('checking');
    expect(of(['ok'], 'reconnecting')).toBe<HeaderState>('reconnecting');
    expect(of(['ok'], 'polling')).toBe<HeaderState>('reconnecting');
    expect(of(['ok', 'never', 'skipped'])).toBe<HeaderState>('live');
  });

  it('counts only the chosen connection’s jobs', async () => {
    serveJobs([job(), job({ profileId: otherId, state: 'failing' })]);
    renderStatus();

    expect(await screen.findByText('Live')).toBeInTheDocument();
  });

  it.each([
    ['failing', 'Failing'],
    ['late', 'Late'],
  ] as const)('shows %s when a job of the chosen connection is', async (state, word) => {
    serveJobs([job(), job({ job: 'queue', state })]);
    renderStatus();

    expect(await screen.findByText(word)).toBeInTheDocument();
  });

  it('shows Not collected yet before the first collection', async () => {
    serveJobs([job({ state: 'never', lastFinishedAt: null })]);
    renderStatus();

    expect(await screen.findByRole('button', { name: 'Not collected yet' })).toBeInTheDocument();
  });

  it('shows Checking… while the collector status loads', async () => {
    server.use(
      http.get('*/api/collector/status', async () => {
        await delay('infinite');
        return HttpResponse.json([]);
      }),
    );
    renderStatus();

    expect(await screen.findByText('Checking…')).toBeInTheDocument();
  });

  it('says the status is unknown on an error, never Live', async () => {
    server.use(http.get('*/api/collector/status', () => problem(500, 'Server error')));
    renderStatus();

    expect(await screen.findByText('Status unknown', {}, { timeout: 3000 })).toBeInTheDocument();
    expect(screen.queryByText('Live')).toBeNull();
  });

  it('lists each job and collection with its state and last collection time on hover and focus; Escape hides it', async () => {
    serveJobs([
      job(),
      job({ job: 'builds', state: 'late' }),
      job({ collection: 'Fabrikam', job: 'tests', state: 'failing' }),
    ]);
    renderStatus();
    await screen.findByText('Failing');
    const user = userEvent.setup();

    await user.hover(pill());
    const tip = screen.getByRole('tooltip');
    expect(pill()).toHaveAttribute('aria-describedby', tip.id);
    const rows = within(tip)
      .getAllByRole('listitem')
      .map((row) => row.textContent);
    expect(rows).toEqual([
      expect.stringMatching(/^All collections · AgentsOK · 1\d s ago$/),
      expect.stringMatching(/^DefaultCollection · Pipeline runsLate · 1\d s ago$/),
      expect.stringMatching(/^Fabrikam · TestsFailing · 1\d s ago$/),
    ]);
    await user.unhover(pill());
    expect(screen.queryByRole('tooltip')).toBeNull();

    act(() => {
      pill().focus();
    });
    expect(screen.getByRole('tooltip')).toBeVisible();
    fireEvent.keyDown(pill(), { key: 'Escape' });
    expect(screen.queryByRole('tooltip')).toBeNull();
  });

  it('shows a server-wide job as All collections, first (F-081)', async () => {
    serveJobs([
      job({ job: 'builds', collection: 'Archive' }),
      job({ job: 'builds' }),
      job({ job: 'queue' }),
      job(),
    ]);
    renderStatus();
    await screen.findByText('Live');
    const user = userEvent.setup();

    await user.hover(pill());

    const rows = within(screen.getByRole('tooltip'))
      .getAllByRole('listitem')
      .map((row) => row.textContent);
    expect(rows).toEqual([
      expect.stringMatching(/^All collections · AgentsOK · /),
      expect.stringMatching(/^All collections · QueueOK · /),
      expect.stringMatching(/^Archive · Pipeline runsOK · /),
      expect.stringMatching(/^DefaultCollection · Pipeline runsOK · /),
    ]);
  });

  it.each<ThemePreference>(['light', 'dark'])(
    'has no serious accessibility violations with its details open in the %s theme',
    async (theme) => {
      writeThemePreference(theme);
      serveJobs([job(), job({ job: 'queue', state: 'late' })]);
      server.use(http.get('*/api/connections', () => HttpResponse.json([{ id, name: 'Local mock' }])));
      const { user } = renderApp('/settings');
      await screen.findByText('Late');

      await user.hover(screen.getByRole('button', { name: 'Late' }));
      expect(screen.getByRole('tooltip')).toBeVisible();

      const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
      expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
    },
  );
});
