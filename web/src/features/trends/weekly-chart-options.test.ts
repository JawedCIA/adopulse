import { describe, expect, it } from 'vitest';

import { formatHours, formatRate } from './api';
import { weeklyChartOptions } from './weekly-chart-options';

const colors = { series: 's', text: 't', muted: 'm', grid: 'g', surface: 'f' };

describe('weeklyChartOptions', () => {
  it('draws bars for counts and a gapped line for rates, with the tooltip inside the chart', () => {
    const bars = weeklyChartOptions(['2026-11-09', '2026-11-16'], [3, 0], 'bar', String, colors) as {
      series: { type: string; data: (number | null)[] }[];
      tooltip: { renderMode: string };
    };
    const line = weeklyChartOptions(
      ['2026-11-09', '2026-11-16'],
      [null, 0.8],
      'line',
      formatRate,
      colors,
    ) as {
      series: { type: string; data: (number | null)[]; connectNulls: boolean }[];
    };

    expect([bars.series[0]?.type, bars.series[0]?.data]).toEqual(['bar', [3, 0]]);
    expect([line.series[0]?.type, line.series[0]?.data, line.series[0]?.connectNulls]).toEqual([
      'line',
      [null, 0.8],
      false,
    ]);
    expect(bars.tooltip.renderMode).toBe('richText');
  });
});

describe('trend formats', () => {
  it('writes hours and rates for people', () => {
    expect([formatHours(0.5), formatHours(13), formatHours(60), formatHours(null)]).toEqual([
      '30 min',
      '13 h',
      '2.5 d',
      '–',
    ]);
    expect([formatRate(0.5), formatRate(1), formatRate(null)]).toEqual(['50%', '100%', '–']);
  });
});
