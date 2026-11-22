import type { ChartOptions } from '@/lib/charts';

import type { EnvironmentNameSummary } from './api';

/** The most environment names drawn as their own line; the rest add up as Other. */
export const maxNamedSeries = 6;

export type EnvironmentSeries = { name: string; values: number[] };

/** The busiest names in order, each with its weekly counts, and the rest summed as Other when there are any. */
export function environmentSeries(names: EnvironmentNameSummary[], weeks: number): EnvironmentSeries[] {
  const named = names.slice(0, maxNamedSeries).map((name) => ({ name: name.name, values: name.weekly }));
  const rest = names.slice(maxNamedSeries);
  if (rest.length === 0) {
    return named;
  }
  const other = Array.from({ length: weeks }, (_, index) =>
    rest.reduce((sum, name) => sum + (name.weekly[index] ?? 0), 0),
  );
  return [...named, { name: 'Other', values: other }];
}

/** Colors read from the theme tokens, so the chart follows light and dark. */
export type EnvironmentColors = {
  series: string[];
  other: string;
  text: string;
  muted: string;
  grid: string;
  surface: string;
};

// Each line also gets its own marker shape, so lines of close colors stay apart without color.
const symbols = ['circle', 'rect', 'triangle', 'diamond', 'roundRect', 'pin'];

type TooltipParam = { dataIndex?: number };

/** Weekly deployments per environment name (F-067): one line per name, a legend, and a tooltip listing every line. */
export function environmentChartOptions(
  weeks: string[],
  series: EnvironmentSeries[],
  colors: EnvironmentColors,
): ChartOptions {
  const colorOf = (index: number, name: string) =>
    name === 'Other' && index >= maxNamedSeries
      ? colors.other
      : (colors.series[index % colors.series.length] ?? colors.other);
  return {
    animation: false,
    textStyle: { fontFamily: 'Inter Variable, ui-sans-serif, system-ui, sans-serif', color: colors.text },
    grid: { left: 8, right: 16, top: 40, bottom: 8, containLabel: true },
    legend: { top: 0, textStyle: { color: colors.text }, icon: 'roundRect' },
    tooltip: {
      trigger: 'axis',
      // Drawn inside the chart: no HTML is injected into the page (the CSP allows no inline styles).
      renderMode: 'richText',
      backgroundColor: colors.surface,
      borderColor: colors.grid,
      textStyle: { color: colors.text },
      formatter: (params: TooltipParam | TooltipParam[]) => {
        const first = Array.isArray(params) ? params[0] : params;
        const index = first?.dataIndex;
        if (index === undefined) {
          return '';
        }
        const lines = series.map((line) => `${line.name}: ${String(line.values[index] ?? 0)}`);
        return [`Week of ${weeks[index] ?? ''}`, ...lines].join('\n');
      },
    },
    xAxis: {
      type: 'category',
      data: weeks,
      axisLine: { lineStyle: { color: colors.grid } },
      axisTick: { show: false },
      axisLabel: { color: colors.muted, hideOverlap: true },
    },
    yAxis: {
      type: 'value',
      minInterval: 1,
      axisLabel: { color: colors.muted },
      splitLine: { lineStyle: { color: colors.grid } },
    },
    series: series.map((line, index) => ({
      type: 'line',
      name: line.name,
      symbol: symbols[index % symbols.length],
      symbolSize: 7,
      showSymbol: true,
      lineStyle: { color: colorOf(index, line.name), width: 2 },
      itemStyle: { color: colorOf(index, line.name) },
      data: line.values,
    })),
  };
}
