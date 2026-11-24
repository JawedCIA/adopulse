// A stand-in for @microsoft/signalr (F-026), installed for every DOM test by setup.ts, so no test opens a real
// connection. Tests drive a connection through `fakeConnections`: resolve or fail start(), refuse a Join, push
// a message, or drop and restore the connection.
import { vi } from 'vitest';

type RetryPolicy = {
  nextRetryDelayInMilliseconds: (context: { previousRetryCount: number }) => number | null;
};
type Callback = (...args: unknown[]) => void;

export class FakeHubConnection {
  readonly url: string;
  readonly options: unknown;
  readonly retryPolicy: RetryPolicy | undefined;
  readonly handlers = new Map<string, Callback>();
  private readonly reconnecting: Callback[] = [];
  private readonly reconnected: Callback[] = [];
  private readonly closed: Callback[] = [];

  /** Resolves by default; a test can make it fail with mockRejectedValueOnce. */
  readonly start = vi.fn<() => Promise<void>>(() => Promise.resolve());
  readonly stop = vi.fn<() => Promise<void>>(() => Promise.resolve());
  readonly invoke = vi.fn<(method: string, ...args: unknown[]) => Promise<unknown>>(() => Promise.resolve());

  constructor(url: string, options: unknown, retryPolicy: RetryPolicy | undefined) {
    this.url = url;
    this.options = options;
    this.retryPolicy = retryPolicy;
  }

  on(name: string, handler: Callback) {
    // SignalR matches client method names without regard to case.
    this.handlers.set(name.toLowerCase(), handler);
  }

  onreconnecting(callback: Callback) {
    this.reconnecting.push(callback);
  }

  onreconnected(callback: Callback) {
    this.reconnected.push(callback);
  }

  onclose(callback: Callback) {
    this.closed.push(callback);
  }

  /** The server calls a client method. */
  emit(name: string, ...args: unknown[]) {
    this.handlers.get(name.toLowerCase())?.(...args);
  }

  dropConnection() {
    this.reconnecting.forEach((callback) => {
      callback(new Error('connection lost'));
    });
  }

  restoreConnection() {
    this.reconnected.forEach((callback) => {
      callback('new-connection-id');
    });
  }

  close() {
    this.closed.forEach((callback) => {
      callback();
    });
  }
}

export const fakeConnections: FakeHubConnection[] = [];

export class HubConnectionBuilder {
  private url = '';
  private options: unknown;
  private retryPolicy: RetryPolicy | undefined;

  withUrl(url: string, options?: unknown) {
    this.url = url;
    this.options = options;
    return this;
  }

  withAutomaticReconnect(retryPolicy: RetryPolicy) {
    this.retryPolicy = retryPolicy;
    return this;
  }

  configureLogging() {
    return this;
  }

  build() {
    const connection = new FakeHubConnection(this.url, this.options, this.retryPolicy);
    fakeConnections.push(connection);
    return connection;
  }
}

export const LogLevel = { Trace: 0, Debug: 1, Information: 2, Warning: 3, Error: 4, Critical: 5, None: 6 };
