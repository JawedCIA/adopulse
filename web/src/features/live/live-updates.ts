import { HubConnectionBuilder, LogLevel, type HubConnection } from '@microsoft/signalr';
import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useRef, useState } from 'react';
import { z } from 'zod';

import { ANTIFORGERY_HEADER } from '@/lib/api-client';

import { invalidateForChange } from './live-queries';

export const LIVE_HUB_PATH = '/hubs/live';

/**
 * What the server sends when a collector run finishes (F-026). It names what changed and carries no data. The
 * collection is null for a server-wide job such as agents and queue (F-081).
 */
export const liveChangeSchema = z.object({
  connectionId: z.uuid(),
  collection: z.string().nullable(),
  job: z.string(),
  finishedAt: z.string(),
});

export type LiveChange = z.infer<typeof liveChangeSchema>;

/**
 * `live`: connected and following the chosen connection. `reconnecting`: trying again quickly after a drop or a
 * failed start. `polling`: no live connection (yet, or for a while); pages refresh on their own timers, which stay
 * on in every state. `connecting`: the first attempt has not finished yet (F-034), so the header does not claim a
 * dropped connection before there was one.
 */
export type LiveState = 'connecting' | 'live' | 'reconnecting' | 'polling';

const quickRetries = [0, 2_000, 10_000];
const steadyRetry = 30_000;

/** Wait before retry number `attempt` (from 0): 0, 2, 10, 30 seconds, then every 30 seconds. */
export function retryDelay(attempt: number): number {
  return quickRetries[attempt] ?? steadyRetry;
}

/** Past the quick retries the indicator says pages update on their timers, not that it is reconnecting. */
function stateWhileRetrying(attempt: number): LiveState {
  return attempt < quickRetries.length ? 'reconnecting' : 'polling';
}

type Listener = {
  onState: (state: LiveState) => void;
  onChange: (change: LiveChange) => void;
};

/**
 * One hub connection for the app. It follows one connection profile at a time (Join, and Leave when the choice
 * changes), rejoins after a reconnect, and retries a failed start with the same backoff as a dropped connection.
 */
export class LiveUpdates {
  private readonly connection: HubConnection;
  private readonly listener: Listener;
  private wanted: string | undefined;
  private joined: string | undefined;
  private connected = false;
  private started = false;
  private disposed = false;
  private attempt = 0;
  private retryTimer: ReturnType<typeof setTimeout> | undefined;
  private following: Promise<void> = Promise.resolve();

  constructor(listener: Listener) {
    this.listener = listener;
    this.connection = new HubConnectionBuilder()
      // The API requires the antiforgery header on negotiation; the WebSocket itself then uses the negotiated id.
      .withUrl(LIVE_HUB_PATH, { headers: { [ANTIFORGERY_HEADER]: '1' } })
      .withAutomaticReconnect({
        nextRetryDelayInMilliseconds: ({ previousRetryCount }) => {
          this.listener.onState(stateWhileRetrying(previousRetryCount));
          return retryDelay(previousRetryCount);
        },
      })
      .configureLogging(LogLevel.None)
      .build();

    this.connection.on('dataChanged', (message: unknown) => {
      const change = liveChangeSchema.safeParse(message);
      if (change.success && change.data.connectionId === this.joined) {
        this.listener.onChange(change.data);
      }
    });
    this.connection.onreconnecting(() => {
      this.connected = false;
      this.joined = undefined;
      this.listener.onState('reconnecting');
    });
    this.connection.onreconnected(() => {
      this.connected = true;
      void this.follow();
    });
    this.connection.onclose(() => {
      this.connected = false;
      this.joined = undefined;
      if (!this.disposed) {
        this.retryStart();
      }
    });
  }

  /** Follows `connectionId` (or nothing). The hub connection starts with the first connection to follow. */
  setConnection(connectionId: string | undefined): void {
    this.wanted = connectionId;
    if (!this.started && connectionId !== undefined) {
      this.started = true;
      void this.start();
      return;
    }
    if (this.connected) {
      void this.follow();
    }
  }

  dispose(): void {
    this.disposed = true;
    clearTimeout(this.retryTimer);
    void this.connection.stop();
  }

  private async start(): Promise<void> {
    try {
      await this.connection.start();
    } catch {
      this.retryStart();
      return;
    }
    if (this.disposed) {
      return;
    }
    this.attempt = 0;
    this.connected = true;
    await this.follow();
  }

  private retryStart(): void {
    if (this.disposed) {
      return;
    }
    const attempt = this.attempt;
    this.attempt += 1;
    this.listener.onState(stateWhileRetrying(attempt));
    this.retryTimer = setTimeout(() => void this.start(), retryDelay(attempt));
  }

  /** Leaves the group followed so far, if the choice changed, and joins the wanted one; one change at a time. */
  private follow(): Promise<void> {
    this.following = this.following.then(() => this.followOnce());
    return this.following;
  }

  private async followOnce(): Promise<void> {
    const wanted = this.wanted;
    if (this.disposed || !this.connected) {
      return;
    }
    try {
      if (this.joined !== undefined && this.joined !== wanted) {
        const previous = this.joined;
        this.joined = undefined;
        await this.connection.invoke('Leave', previous);
      }
      if (wanted !== undefined && this.joined !== wanted) {
        await this.connection.invoke('Join', wanted);
        this.joined = wanted;
      }
    } catch {
      // Refused (an unknown connection) or the connection dropped; either way nothing live arrives.
      this.listener.onState('polling');
      return;
    }
    this.listener.onState(wanted === undefined ? 'polling' : 'live');
  }
}

/**
 * Keeps the app's hub connection following `connectionId` and refetches what each finished run fed. Returns the
 * connection state for the header indicator. Polling stays on regardless; this only makes updates arrive sooner.
 */
export function useLiveUpdates(connectionId: string | undefined): LiveState {
  const queryClient = useQueryClient();
  const [state, setState] = useState<LiveState>('connecting');
  const live = useRef<LiveUpdates | null>(null);

  useEffect(() => {
    const updates = new LiveUpdates({
      onState: setState,
      onChange: (change) => void invalidateForChange(queryClient, change),
    });
    live.current = updates;
    return () => {
      updates.dispose();
      live.current = null;
    };
  }, [queryClient]);

  useEffect(() => {
    live.current?.setConnection(connectionId);
  }, [connectionId]);

  return state;
}
