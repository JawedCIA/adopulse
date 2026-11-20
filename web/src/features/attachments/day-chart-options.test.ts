import { describe, expect, it } from 'vitest';

import { formatBytes } from './api';
import { dayChartOptions } from './day-chart-options';

const colors = { bar: 'bar', text: 'text', muted: 'muted', grid: 'grid', surface: 'surface' };

const days = [
  { date: '2026-11-18', attachments: 3, bytes: 3000 },
  { date: '2026-11-19', attachments: 0, bytes: 0 },
  { date: '2026-11-20', attachments: 5, bytes: 1_500_000 },
];

type Series = { type: string; data: number[] };
type Axis = { data?: string[] };

describe('dayChartOptions', () => {
  it('draws one bar per day with the number of files attached', () => {
    const options = dayChartOptions(days, colors) as { series: Series[]; xAxis: Axis };

    expect(options.xAxis.data).toEqual(['2026-11-18', '2026-11-19', '2026-11-20']);
    expect(options.series[0]?.type).toBe('bar');
    expect(options.series[0]?.data).toEqual([3, 0, 5]);
  });

  it('draws its tooltip inside the chart, not as injected HTML', () => {
    const options = dayChartOptions(days, colors) as { tooltip: { renderMode: string } };

    expect(options.tooltip.renderMode).toBe('richText');
  });
});

describe('formatBytes', () => {
  it('writes sizes short in binary units', () => {
    expect([formatBytes(980), formatBytes(1434), formatBytes(12 * 1024 * 1024), formatBytes(0)]).toEqual([
      '980 B',
      '1.4 KB',
      '12 MB',
      '0 B',
    ]);
  });
});
