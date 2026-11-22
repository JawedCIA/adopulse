import { describe, expect, it } from 'vitest';

import type { EnvironmentNameSummary } from './api';
import { environmentChartOptions, environmentSeries } from './environment-chart-options';

const name = (title: string, weekly: number[]): EnvironmentNameSummary => ({
  name: title,
  environments: 1,
  deployments: weekly.reduce((sum, value) => sum + value, 0),
  successRate: 1,
  weekly,
});

const colors = {
  series: ['#1', '#2', '#3', '#4', '#5', '#6'],
  other: '#other',
  text: '#text',
  muted: '#muted',
  grid: '#grid',
  surface: '#surface',
};

type Line = { name: string; symbol: string; lineStyle: { color: string }; data: number[] };
type Options = {
  series: Line[];
  tooltip: { formatter: (params: { dataIndex?: number }[]) => string };
};

describe('environment series', () => {
  it('keeps up to six names and adds the rest up as Other, week by week', () => {
    const names = ['Dev', 'Test', 'QA', 'UAT', 'Staging', 'Production', 'Sandbox', 'Demo'].map(
      (title, index) => name(title, [index, 1]),
    );

    const series = environmentSeries(names, 2);

    expect(series.map((line) => line.name)).toEqual([
      'Dev',
      'Test',
      'QA',
      'UAT',
      'Staging',
      'Production',
      'Other',
    ]);
    expect(series[6]?.values).toEqual([6 + 7, 2]);
  });

  it('has no Other line when six names or fewer', () => {
    expect(
      environmentSeries([name('Dev', [1]), name('Production', [0])], 1).map((line) => line.name),
    ).toEqual(['Dev', 'Production']);
  });
});

describe('environment chart options', () => {
  it('draws one line per name with its own color and marker, Other in the neutral color', () => {
    const series = environmentSeries(
      ['A', 'B', 'C', 'D', 'E', 'F', 'G'].map((title) => name(title, [1, 2])),
      2,
    );

    const options = environmentChartOptions(
      ['2026-11-09', '2026-11-16'],
      series,
      colors,
    ) as unknown as Options;

    expect(options.series.map((line) => line.lineStyle.color)).toEqual([
      '#1',
      '#2',
      '#3',
      '#4',
      '#5',
      '#6',
      '#other',
    ]);
    expect(new Set(options.series.slice(0, 6).map((line) => line.symbol)).size).toBe(6);
    expect(options.series[0]?.data).toEqual([1, 2]);
  });

  it('lists every line for the week in the tooltip', () => {
    const series = environmentSeries([name('Dev', [3, 5]), name('Production', [0, 1])], 2);

    const options = environmentChartOptions(
      ['2026-11-09', '2026-11-16'],
      series,
      colors,
    ) as unknown as Options;

    expect(options.tooltip.formatter([{ dataIndex: 1 }])).toBe('Week of 2026-11-16\nDev: 5\nProduction: 1');
  });
});
