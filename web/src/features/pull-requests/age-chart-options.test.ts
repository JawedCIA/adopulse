import { describe, expect, it } from 'vitest';

import { ageChartOptions, ageLabels } from './age-chart-options';

const colors = { bar: 'bar', old: 'old', text: 'text', muted: 'muted', grid: 'grid', surface: 'surface' };

const ages = [
  { bucket: 'under1d', count: 4 },
  { bucket: '1to3d', count: 3 },
  { bucket: '3to7d', count: 2 },
  { bucket: '7to30d', count: 1 },
  { bucket: 'over30d', count: 5 },
];

type Series = { type: string; data: { value: number; itemStyle: { color: string } }[] };
type Axis = { data?: string[] };

describe('ageChartOptions', () => {
  it('draws one bar per age range in order, the oldest ranges in the warning color', () => {
    const options = ageChartOptions(ages, colors) as { series: Series[]; xAxis: Axis };

    expect(options.xAxis.data).toEqual([
      'Under 1 day',
      '1 to 3 days',
      '3 to 7 days',
      '7 to 30 days',
      'Over 30 days',
    ]);
    expect(options.series[0]?.type).toBe('bar');
    expect(options.series[0]?.data.map((bar) => bar.value)).toEqual([4, 3, 2, 1, 5]);
    expect(options.series[0]?.data.map((bar) => bar.itemStyle.color)).toEqual([
      'bar',
      'bar',
      'bar',
      'old',
      'old',
    ]);
    expect(ageLabels.over30d).toBe('Over 30 days');
  });

  it('draws its tooltip inside the chart, not as injected HTML', () => {
    const options = ageChartOptions(ages, colors) as { tooltip: { renderMode: string } };

    expect(options.tooltip.renderMode).toBe('richText');
  });
});
