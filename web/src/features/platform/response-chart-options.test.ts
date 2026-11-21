import { describe, expect, it } from 'vitest';

import { areaName, formatMs, formatShare } from './api';
import { responseChartOptions } from './response-chart-options';

const colors = { p50: 'p50', p95: 'p95', text: 'text', muted: 'muted', grid: 'grid', surface: 'surface' };

const points = [
  { start: '2026-11-21T11:50:00Z', requests: 0, errors: 0, p50Ms: null, p95Ms: null, availability: null },
  { start: '2026-11-21T11:55:00Z', requests: 12, errors: 1, p50Ms: 100, p95Ms: 240, availability: 1 },
];

type Series = { name: string; type: string; data: (number | null)[]; connectNulls: boolean };

describe('responseChartOptions', () => {
  it('draws p50 and p95 lines with a gap where nothing was sent', () => {
    const options = responseChartOptions(points, colors, false) as {
      series: Series[];
      xAxis: { data: string[] };
    };

    expect(options.series.map((series) => [series.name, series.type])).toEqual([
      ['p50', 'line'],
      ['p95', 'line'],
    ]);
    expect(options.series[1]?.data).toEqual([null, 240]);
    expect(options.series.every((series) => !series.connectNulls)).toBe(true);
    expect(options.xAxis.data).toHaveLength(2);
  });

  it('draws its tooltip inside the chart, not as injected HTML', () => {
    const options = responseChartOptions(points, colors, true) as { tooltip: { renderMode: string } };

    expect(options.tooltip.renderMode).toBe('richText');
  });
});

describe('platform formats', () => {
  it('writes durations, shares, and area names for people', () => {
    expect([formatMs(240), formatMs(2400), formatMs(null)]).toEqual(['240 ms', '2.4 s', '–']);
    expect([formatShare(1), formatShare(0.995), formatShare(5 / 8), formatShare(null)]).toEqual([
      '100%',
      '99.5%',
      '62.5%',
      '–',
    ]);
    expect([areaName('wit'), areaName('distributedtask'), areaName('newarea')]).toEqual([
      'Work items',
      'Agents and queues',
      'newarea',
    ]);
  });
});
