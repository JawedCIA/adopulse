import { describe, expect, it } from 'vitest';

import { serverStatus, type ServerInputs } from './server-status';

// F-086: the Azure DevOps server band: healthy, degraded, down, or unknown, never green on old data.

const now = Date.parse('2026-12-04T10:00:00Z');
const ago = (seconds: number) => new Date(now - seconds * 1000).toISOString();

function inputs(overrides: Partial<ServerInputs> = {}): ServerInputs {
  return {
    platform: { status: 'up', reasons: [], lastContact: ago(20), p95Ms: 240 },
    collections: 2,
    collectionsAnswering: 2,
    freshness: [{ collection: 'DefaultCollection', asOf: ago(20), collectorState: 'ok' }],
    now,
    ...overrides,
  };
}

describe('server status', () => {
  it('is healthy when the server answers, every collection answers, and the data is current', () => {
    expect(serverStatus(inputs())).toEqual({
      tone: 'healthy',
      label: 'Healthy',
      detail: 'Last heard from the server 20 s ago',
    });
  });

  it('is down with the reason when the server does not answer', () => {
    const status = serverStatus(
      inputs({
        platform: { status: 'down', reasons: ['No answer for 3 checks'], lastContact: ago(200), p95Ms: null },
      }),
    );

    expect(status).toEqual({ tone: 'down', label: 'Down', detail: 'No answer for 3 checks' });
  });

  it('is degraded when the server is slow or failing some requests, with the reason', () => {
    const status = serverStatus(
      inputs({
        platform: { status: 'degraded', reasons: ['p95 2.4 s, over 2 s'], lastContact: ago(20), p95Ms: 2400 },
      }),
    );

    expect(status).toEqual({ tone: 'degraded', label: 'Degraded', detail: 'p95 2.4 s, over 2 s' });
  });

  it('is degraded when a collection does not answer', () => {
    expect(serverStatus(inputs({ collectionsAnswering: 1 }))).toEqual({
      tone: 'degraded',
      label: 'Degraded',
      detail: '1 of 2 collections answering',
    });
  });

  it.each(['late', 'failing'] as const)('is unknown, never healthy, when the collector is %s', (state) => {
    const status = serverStatus(
      inputs({
        platform: { status: 'up', reasons: [], lastContact: ago(600), p95Ms: 240 },
        freshness: [{ collection: 'DefaultCollection', asOf: ago(600), collectorState: state }],
      }),
    );

    expect(status).toEqual({
      tone: 'unknown',
      label: 'Data is stale',
      detail: 'Last heard from the server 10 min ago',
    });
  });

  it('is unknown when the last contact is over 5 minutes old, even if the collector says ok', () => {
    const status = serverStatus(
      inputs({ platform: { status: 'up', reasons: [], lastContact: ago(400), p95Ms: 240 } }),
    );

    expect(status.tone).toBe('unknown');
    expect(status.detail).toBe('Last heard from the server 6 min ago');
  });

  it('waits for the first check before saying anything', () => {
    expect(
      serverStatus(inputs({ platform: { status: 'unknown', reasons: [], lastContact: null, p95Ms: null } })),
    ).toEqual({
      tone: 'unknown',
      label: 'Not checked yet',
      detail: 'Waiting for the first check of the server',
    });
    expect(serverStatus(inputs({ platform: undefined })).label).toBe('Not checked yet');
  });
});
