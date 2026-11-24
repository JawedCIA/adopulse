import { QueryClientProvider } from '@tanstack/react-query';
import { act, render, screen, within } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import { SelectedConnectionProvider } from '@/features/connections/selected-connection';
import { fakeConnections, type FakeHubConnection } from '@/test/fake-signalr';
import { server } from '@/test/msw';
import { renderApp, testQueryClient } from '@/test/render-app';

import { LiveStatus, LiveStatusView } from './live-status';

const id = '11111111-1111-4111-8111-111111111111';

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

describe('live status indicator (F-026)', () => {
  it.each([
    ['live', 'Live', 'motion-safe:animate-ping'],
    ['reconnecting', 'Reconnecting…', 'motion-safe:animate-spin'],
    ['polling', 'Updates every 30 s', null],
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
    renderStatus();

    expect(await screen.findByRole('status')).toHaveTextContent('Live');
    expect(hub().invoke).toHaveBeenCalledWith('Join', id);

    act(() => {
      hub().dropConnection();
    });
    expect(screen.getByRole('status')).toHaveTextContent('Reconnecting…');

    act(() => {
      hub().retryPolicy?.nextRetryDelayInMilliseconds({ previousRetryCount: 3 });
    });
    expect(screen.getByRole('status')).toHaveTextContent('Updates every 30 s');
  });

  it('refetches the queries a finished run fed when a change arrives', async () => {
    const queryClient = renderStatus();
    await screen.findByText('Live');
    queryClient.setQueryData(['ops', 'all-agents', id], []);
    queryClient.setQueryData(['insights', 'work-items', id, null], {});

    await act(async () => {
      hub().emit('dataChanged', {
        connectionId: id,
        collection: 'DefaultCollection',
        job: 'agents',
        finishedAt: '2026-11-24T09:00:00Z',
      });
      await Promise.resolve();
    });

    expect(queryClient.getQueryState(['ops', 'all-agents', id])?.isInvalidated).toBe(true);
    expect(queryClient.getQueryState(['insights', 'work-items', id, null])?.isInvalidated).toBe(false);
  });

  it('sits in the app header', async () => {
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
