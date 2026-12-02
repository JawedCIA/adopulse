import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { fakeConnections, type FakeHubConnection } from '@/test/fake-signalr';

import { LiveUpdates, retryDelay, type LiveChange, type LiveState } from './live-updates';

const first = '11111111-1111-4111-8111-111111111111';
const second = '22222222-2222-4222-8222-222222222222';

/** A finished run; agents is server-wide, so it names no collection (F-081). */
function change(overrides: Partial<LiveChange> = {}): LiveChange {
  return {
    connectionId: first,
    collection: null,
    job: 'agents',
    finishedAt: '2026-11-24T09:00:00Z',
    ...overrides,
  };
}

describe('LiveUpdates (F-026)', () => {
  let states: LiveState[];
  let changes: LiveChange[];
  let live: LiveUpdates;
  let hub: FakeHubConnection;

  beforeEach(() => {
    vi.useFakeTimers();
    states = [];
    changes = [];
    live = new LiveUpdates({
      onState: (state) => states.push(state),
      onChange: (item) => changes.push(item),
    });
    const built = fakeConnections.at(-1);
    if (built === undefined) {
      throw new Error('LiveUpdates built no hub connection');
    }
    hub = built;
  });

  afterEach(() => {
    live.dispose();
    vi.useRealTimers();
  });

  /** Lets pending promises (start, invoke) settle. */
  const settle = () => vi.advanceTimersByTimeAsync(0);

  it('connects to /hubs/live and sends the antiforgery header on negotiation', () => {
    expect(hub.url).toBe('/hubs/live');
    expect(hub.options).toEqual({ headers: { 'X-AdoPulse-Request': '1' } });
  });

  it('does not connect until a connection is chosen', async () => {
    live.setConnection(undefined);
    await settle();

    expect(hub.start).not.toHaveBeenCalled();
    expect(states).toEqual([]);
  });

  it('starts, joins the chosen connection, and is live', async () => {
    live.setConnection(first);
    await settle();

    expect(hub.start).toHaveBeenCalledTimes(1);
    expect(hub.invoke).toHaveBeenCalledWith('Join', first);
    expect(states.at(-1)).toBe('live');
  });

  it('leaves the old connection and joins the new one when the choice changes', async () => {
    live.setConnection(first);
    await settle();

    live.setConnection(second);
    await settle();

    expect(hub.invoke.mock.calls).toEqual([
      ['Join', first],
      ['Leave', first],
      ['Join', second],
    ]);
    expect(states.at(-1)).toBe('live');
  });

  it('falls back to polling when the join is refused', async () => {
    hub.invoke.mockRejectedValueOnce(new Error('Unknown connection.'));

    live.setConnection(first);
    await settle();

    expect(states.at(-1)).toBe('polling');
  });

  it('retries a failed start after 0, 2, 10, and 30 seconds, then every 30 seconds', async () => {
    hub.start.mockRejectedValue(new Error('offline'));
    live.setConnection(first);
    await settle();
    expect(hub.start).toHaveBeenCalledTimes(2);
    expect(states.at(-1)).toBe('reconnecting');

    await vi.advanceTimersByTimeAsync(1_999);
    expect(hub.start).toHaveBeenCalledTimes(2);
    await vi.advanceTimersByTimeAsync(1);
    expect(hub.start).toHaveBeenCalledTimes(3);

    await vi.advanceTimersByTimeAsync(10_000);
    expect(hub.start).toHaveBeenCalledTimes(4);
    expect(states.at(-1)).toBe('polling');

    await vi.advanceTimersByTimeAsync(30_000);
    expect(hub.start).toHaveBeenCalledTimes(5);
    await vi.advanceTimersByTimeAsync(30_000);
    expect(hub.start).toHaveBeenCalledTimes(6);
    expect(states.at(-1)).toBe('polling');

    hub.start.mockResolvedValue(undefined);
    await vi.advanceTimersByTimeAsync(30_000);
    expect(hub.start).toHaveBeenCalledTimes(7);
    expect(hub.invoke).toHaveBeenCalledWith('Join', first);
    expect(states.at(-1)).toBe('live');
  });

  it('uses the same backoff when an established connection drops', () => {
    const policy = hub.retryPolicy;

    const delays = [0, 1, 2, 3, 4, 9].map((count) =>
      policy?.nextRetryDelayInMilliseconds({ previousRetryCount: count }),
    );

    expect(delays).toEqual([0, 2_000, 10_000, 30_000, 30_000, 30_000]);
    expect([0, 1, 2, 3, 4].map(retryDelay)).toEqual([0, 2_000, 10_000, 30_000, 30_000]);
  });

  it('shows reconnecting while retrying quickly, polling once retries are 30 seconds apart', async () => {
    live.setConnection(first);
    await settle();

    hub.dropConnection();
    expect(states.at(-1)).toBe('reconnecting');
    hub.retryPolicy?.nextRetryDelayInMilliseconds({ previousRetryCount: 2 });
    expect(states.at(-1)).toBe('reconnecting');
    hub.retryPolicy?.nextRetryDelayInMilliseconds({ previousRetryCount: 3 });
    expect(states.at(-1)).toBe('polling');
  });

  it('rejoins after reconnecting and is live again', async () => {
    live.setConnection(first);
    await settle();
    hub.dropConnection();

    hub.restoreConnection();
    await settle();

    expect(hub.invoke.mock.calls).toEqual([
      ['Join', first],
      ['Join', first],
    ]);
    expect(states.at(-1)).toBe('live');
  });

  it('starts again with the backoff if the connection closes for good', async () => {
    live.setConnection(first);
    await settle();

    hub.close();
    await settle();

    expect(hub.start).toHaveBeenCalledTimes(2);
    expect(states.at(-1)).toBe('live');
  });

  it('passes on changes for the followed connection only, and ignores malformed ones', async () => {
    live.setConnection(first);
    await settle();

    hub.emit('dataChanged', change());
    hub.emit('dataChanged', change({ connectionId: second }));
    hub.emit('dataChanged', { connectionId: first });

    expect(changes).toEqual([change()]);
  });

  it('passes on a server-wide change with no collection and a per-collection one with its name (F-081)', async () => {
    live.setConnection(first);
    await settle();

    hub.emit('dataChanged', change({ job: 'queue', collection: null }));
    hub.emit('dataChanged', change({ job: 'builds', collection: 'DefaultCollection' }));

    expect(changes).toEqual([
      change({ job: 'queue', collection: null }),
      change({ job: 'builds', collection: 'DefaultCollection' }),
    ]);
  });

  it('stops the connection and its retries when disposed', async () => {
    hub.start.mockRejectedValue(new Error('offline'));
    live.setConnection(first);
    await settle();

    live.dispose();
    await vi.advanceTimersByTimeAsync(60_000);

    expect(hub.stop).toHaveBeenCalled();
    expect(hub.start).toHaveBeenCalledTimes(2);
  });
});
