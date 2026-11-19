import { describe, expect, it } from 'vitest';

import type { TrendPoint } from './api';
import { trendChartOptions } from './trend-chart-options';

const colors = { line: 'line-color', text: 'text', muted: 'muted', grid: 'grid', surface: 'surface' };

const trend: TrendPoint[] = [
  { date: '2026-11-17', runs: 4, passRate: 0.9 },
  { date: '2026-11-18', runs: 0, passRate: null },
  { date: '2026-11-19', runs: 2, passRate: 0.5 },
];

type Series = { type: string; data: (number | null)[]; connectNulls: boolean };
type Axis = { data?: string[]; min?: number; max?: number };

describe('trendChartOptions', () => {
  it('draws one point per day as a percentage, with a gap where no tests ran', () => {
    const options = trendChartOptions(trend, colors) as { series: Series[]; xAxis: Axis; yAxis: Axis };

    expect(options.xAxis.data).toEqual(['2026-11-17', '2026-11-18', '2026-11-19']);
    expect(options.series).toHaveLength(1);
    expect(options.series[0]?.data).toEqual([90, null, 50]);
    expect(options.series[0]?.connectNulls).toBe(false);
    expect(options.yAxis.max).toBe(100);
    expect(options.yAxis.min).toBe(0);
  });

  it('draws its tooltip inside the chart, not as injected HTML', () => {
    const options = trendChartOptions(trend, colors) as { tooltip: { renderMode: string } };

    expect(options.tooltip.renderMode).toBe('richText');
  });
});
