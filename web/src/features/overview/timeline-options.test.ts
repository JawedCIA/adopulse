import { describe, expect, it } from 'vitest';

import type { TimelinePoint } from './api';
import { activityOptions, hourChange, resultsOptions, sparklineOptions } from './timeline-options';

const colors = {
  queued: '#q',
  busy: '#b',
  idle: '#i',
  offline: '#o',
  running: '#r',
  wait: '#w',
  succeeded: '#s',
  failed: '#f',
  text: '#t',
  muted: '#m',
  grid: '#g',
  surface: '#u',
};

function point(minute: number, overrides: Partial<TimelinePoint> = {}): TimelinePoint {
  return {
    minute: new Date(Date.UTC(2026, 10, 24, 11, minute)).toISOString(),
    queued: 2,
    busy: 5,
    idle: 3,
    offline: 1,
    running: 4,
    succeeded: 6,
    failed: 1,
    p95WaitSeconds: 90,
    ...overrides,
  };
}

type Series = {
  name?: string;
  data: (number | null)[];
  yAxisIndex?: number;
  connectNulls?: boolean;
  stack?: string;
};
type Options = {
  animation: boolean;
  series: Series[];
  tooltip: { formatter: (params: { dataIndex?: number }[]) => string };
};

describe('activity chart', () => {
  it('draws one line per series with gaps kept and the p95 wait in minutes on its own axis', () => {
    const options = activityOptions(
      [point(0), point(1, { queued: null, busy: null })],
      colors,
      false,
    ) as unknown as Options;

    expect(options.series.map((series) => series.name)).toEqual([
      'Queued',
      'Busy agents',
      'Idle agents',
      'Offline agents',
      'Running',
      'p95 wait',
    ]);
    expect(options.series[0]?.data).toEqual([2, null]);
    expect(options.series.every((series) => series.connectNulls === false)).toBe(true);
    expect(options.series[5]).toMatchObject({ yAxisIndex: 1, data: [1.5, 1.5] });
  });

  it('lists every series for the minute in the tooltip, and says when there is no data', () => {
    const options = activityOptions(
      [point(0, { running: null, p95WaitSeconds: null })],
      colors,
      false,
    ) as unknown as Options;

    const text = options.tooltip.formatter([{ dataIndex: 0 }]);

    expect(text).toContain('Busy agents: 5');
    expect(text).toContain('Running: no data');
    expect(text).toContain('p95 wait: no jobs started');
  });

  it('animates the move to a new minute, and not at all under reduced motion', () => {
    expect((activityOptions([point(0)], colors, false) as unknown as Options).animation).toBe(true);
    expect((activityOptions([point(0)], colors, true) as unknown as Options).animation).toBe(false);
    expect((resultsOptions([point(0)], colors, true) as unknown as Options).animation).toBe(false);
    expect(
      (
        sparklineOptions({
          values: [1, 2],
          minutes: [],
          format: String,
          color: '#s',
          colors,
          reducedMotion: true,
        }) as unknown as Options
      ).animation,
    ).toBe(false);
  });
});

describe('sparkline', () => {
  it('shows the minute and its value on hover, and says when there is no data', () => {
    const minutes = [point(0).minute, point(1).minute];
    const options = sparklineOptions({
      values: [0.85, null],
      minutes,
      format: (value) => `${String(Math.round(value * 100))}%`,
      color: '#s',
      colors,
      reducedMotion: false,
    }) as unknown as Options;

    expect(options.tooltip.formatter([{ dataIndex: 0 }])).toMatch(/^\d\d:\d\d · 85%$/);
    expect(options.tooltip.formatter([{ dataIndex: 1 }])).toMatch(/^\d\d:\d\d · no data$/);
  });
});

describe('results chart', () => {
  it('stacks succeeded and failed runs per minute', () => {
    const options = resultsOptions(
      [point(0), point(1, { succeeded: 0, failed: 3 })],
      colors,
      false,
    ) as unknown as Options;

    expect(options.series.map((series) => [series.name, series.stack, series.data])).toEqual([
      ['Succeeded', 'runs', [6, 0]],
      ['Failed', 'runs', [1, 3]],
    ]);
  });
});

describe('hour change', () => {
  it('compares the last 15 minutes with the first 15, leaving gaps out', () => {
    const values = [
      ...Array<number>(15).fill(10),
      ...Array<null>(30).fill(null),
      ...Array<number>(14).fill(20),
      null,
    ];

    expect(hourChange(values)).toEqual({ before: 10, now: 20 });
  });

  it('has no change without data at both ends', () => {
    expect(hourChange([...Array<null>(45).fill(null), ...Array<number>(15).fill(4)])).toBeNull();
    expect(hourChange([])).toBeNull();
  });
});
