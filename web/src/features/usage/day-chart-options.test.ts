import { describe, expect, it } from 'vitest';

import { kindLabel } from './api';
import { dayChartOptions } from './day-chart-options';

const colors = { bar: 'bar', text: 'text', muted: 'muted', grid: 'grid', surface: 'surface' };

describe('dayChartOptions', () => {
  it('draws one bar per day with the number of active people', () => {
    const options = dayChartOptions(
      [
        { date: '2026-11-20', people: 3 },
        { date: '2026-11-21', people: 0 },
      ],
      colors,
    ) as {
      series: { type: string; data: number[] }[];
      xAxis: { data: string[] };
      tooltip: { renderMode: string };
    };

    expect(options.xAxis.data).toEqual(['2026-11-20', '2026-11-21']);
    expect(options.series[0]?.type).toBe('bar');
    expect(options.series[0]?.data).toEqual([3, 0]);
    expect(options.tooltip.renderMode).toBe('richText');
  });

  it('names each kind of activity for people', () => {
    expect(Object.values(kindLabel)).toEqual([
      'Changed work items',
      'Requested builds',
      'Opened pull requests',
      'Pushed code',
    ]);
  });
});
