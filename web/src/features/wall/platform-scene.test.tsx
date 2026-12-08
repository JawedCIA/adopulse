import { render, screen, within } from '@testing-library/react';
import { describe, expect, it } from 'vitest';

import type { PlatformHealth } from '@/features/platform/api';

import { PlatformScene } from './scenes';
import type { ResponseQuery } from './wall-response-chart';

// F-097: the Platform focus scene in each state, at the scene's larger sizes.

const totals = {
  requests: 2400,
  errors: 12,
  errorRate: 0.005,
  throttled: 3,
  circuitOpen: 0,
  p50Ms: 85,
  p95Ms: 310,
  maxMs: 2100,
};

function health(overrides: Partial<PlatformHealth> = {}): PlatformHealth {
  return {
    connectionId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa',
    freshness: [],
    window: '24h',
    status: 'up',
    reasons: [],
    availability: 0.998,
    checks: 1440,
    failedChecks: 3,
    lastContact: new Date().toISOString(),
    breaker: 'closed',
    overall: totals,
    areas: [{ area: 'wit', ...totals, p95Ms: 1300 }],
    timeline: [
      {
        start: new Date(Date.now() - 3_600_000).toISOString(),
        requests: 100,
        errors: 0,
        p50Ms: 85,
        p95Ms: 310,
        availability: 1,
      },
    ],
    stuckProjects: [],
    probedAt: null,
    probeAreas: [],
    ...overrides,
  };
}

function scene(response: ResponseQuery) {
  render(<PlatformScene response={response} orientation="landscape" viewportHeight={1080} />);
  return screen.getByRole('region', { name: 'Platform' });
}

describe('the Platform scene', () => {
  it('says it is loading, with dashes for the figures', () => {
    const region = scene({ data: undefined, isPending: true, isError: false });

    expect(within(region).getByText('Loading response time…')).toBeInTheDocument();
    expect(within(region).getByText('Availability, 24 h').nextElementSibling).toHaveTextContent('–');
  });

  it('says when the response time cannot load', () => {
    const region = scene({ data: undefined, isPending: false, isError: true });

    expect(within(region).getByRole('alert')).toHaveTextContent(
      'Response time could not load. The wall tries again by itself.',
    );
  });

  it('says when the server has not been checked and no area answered', () => {
    const region = scene({ data: health({ timeline: [], areas: [] }), isPending: false, isError: false });

    expect(within(region).getByText('No checks of the server yet.')).toBeInTheDocument();
    expect(within(region).getByText('No areas answered in the last 24 hours.')).toBeInTheDocument();
  });

  it('draws the chart with its numbers in words, and the slowest area', () => {
    const region = scene({ data: health(), isPending: false, isError: false });

    expect(
      within(region).getByRole('img', { name: /^Response time, last 24 h: now p95 310 ms, p50 85 ms/ }),
    ).toBeInTheDocument();
    expect(within(region).getByText('Work items')).toBeInTheDocument();
    expect(within(region).getByText('1.3 s')).toBeInTheDocument();
  });

  it('keeps the last good chart when a later fetch fails', () => {
    const region = scene({ data: health(), isPending: false, isError: true });

    expect(within(region).getByRole('img', { name: /^Response time, last 24 h/ })).toBeInTheDocument();
    expect(within(region).queryByRole('alert')).toBeNull();
  });
});
