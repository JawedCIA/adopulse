import { describe, expect, it } from 'vitest';

import type { WaitsResponse } from './api';
import { waitChartOptions, type ChartColors } from './wait-chart-options';

const colors: ChartColors = {
  p50: '#00876a',
  p95: '#4c58d9',
  text: '#0a0540',
  muted: '#4b4873',
  grid: 'rgba(10, 5, 64, 0.1)',
  surface: '#ffffff',
};

const data: WaitsResponse = {
  connectionId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa',
  range: '1h',
  poolId: null,
  sliceSeconds: 300,
  from: '2026-11-17T08:10:00Z',
  to: '2026-11-17T09:10:00Z',
  jobs: 3,
  p50Seconds: 30,
  p95Seconds: 600,
  freshness: [],
  slices: [
    { start: '2026-11-17T08:10:00Z', jobs: 1, p50Seconds: 600, p95Seconds: 600 },
    { start: '2026-11-17T08:15:00Z', jobs: 0, p50Seconds: null, p95Seconds: null },
    { start: '2026-11-17T09:05:00Z', jobs: 2, p50Seconds: 10, p95Seconds: 30 },
  ],
};

type Series = {
  name: string;
  type: string;
  data: [number, number | null][];
  lineStyle: { color: string; type: string; width: number };
  connectNulls: boolean;
};
type Options = {
  series: Series[];
  xAxis: { type: string; min: number; max: number };
  yAxis: { type: string; axisLabel: { formatter: (value: number) => string } } | unknown[];
  legend: { data: string[] };
  tooltip: { trigger: string; renderMode: string };
};

function build() {
  return waitChartOptions(data, colors) as unknown as Options;
}

describe('waitChartOptions', () => {
  it('draws p50 solid and p95 dashed in the theme colors', () => {
    const [p50, p95] = build().series;

    expect(p50?.name).toBe('Median (p50)');
    expect(p50?.lineStyle).toMatchObject({ color: colors.p50, type: 'solid', width: 2 });
    expect(p95?.name).toBe('95th percentile (p95)');
    expect(p95?.lineStyle).toMatchObject({ color: colors.p95, type: 'dashed', width: 2 });
  });

  it('plots each slice at its start and leaves empty slices as gaps', () => {
    const [p50, p95] = build().series;

    expect(p50?.data).toEqual([
      [Date.parse('2026-11-17T08:10:00Z'), 600],
      [Date.parse('2026-11-17T08:15:00Z'), null],
      [Date.parse('2026-11-17T09:05:00Z'), 10],
    ]);
    expect(p95?.data.map(([, value]) => value)).toEqual([600, null, 30]);
    expect(p50?.connectNulls).toBe(false);
  });

  it('uses one time axis over the whole range and one value axis labelled as waits', () => {
    const options = build();

    expect(options.xAxis).toMatchObject({
      type: 'time',
      min: Date.parse(data.from),
      max: Date.parse(data.to),
    });
    expect(Array.isArray(options.yAxis)).toBe(false);
    const yAxis = options.yAxis as { type: string; axisLabel: { formatter: (value: number) => string } };
    expect(yAxis.type).toBe('value');
    expect(yAxis.axisLabel.formatter(90)).toBe('1 min 30 s');
  });

  it('has a legend for both lines and a tooltip drawn in the chart, not as injected HTML', () => {
    const options = build();

    expect(options.legend.data).toEqual(['Median (p50)', '95th percentile (p95)']);
    expect(options.tooltip).toMatchObject({ trigger: 'axis', renderMode: 'richText' });
  });
});
