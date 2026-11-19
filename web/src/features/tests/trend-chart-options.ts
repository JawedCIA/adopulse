import type { ChartOptions } from '@/lib/charts';

import type { TrendPoint } from './api';

/** Colors read from the theme tokens, so the chart follows light and dark. */
export type TrendColors = { line: string; text: string; muted: string; grid: string; surface: string };

type TooltipParam = { axisValue?: string; dataIndex?: number };

const percent = new Intl.NumberFormat(undefined, { style: 'percent', maximumFractionDigits: 1 });

/**
 * The pass rate trend (F-042): one point per day of the window as a percentage from 0 to 100. A day without
 * test runs is a gap, never zero.
 */
export function trendChartOptions(trend: TrendPoint[], colors: TrendColors): ChartOptions {
  return {
    animation: false,
    textStyle: { fontFamily: 'Inter Variable, ui-sans-serif, system-ui, sans-serif', color: colors.text },
    grid: { left: 8, right: 16, top: 16, bottom: 8, containLabel: true },
    tooltip: {
      trigger: 'axis',
      // Drawn inside the chart: no HTML is injected into the page (the CSP allows no inline styles).
      renderMode: 'richText',
      backgroundColor: colors.surface,
      borderColor: colors.grid,
      textStyle: { color: colors.text },
      formatter: (params: TooltipParam | TooltipParam[]) => {
        const first = Array.isArray(params) ? params[0] : params;
        const point = first?.dataIndex === undefined ? undefined : trend[first.dataIndex];
        if (point === undefined) {
          return '';
        }
        return point.passRate === null
          ? `${point.date}\nNo test runs`
          : `${point.date}\nPass rate ${percent.format(point.passRate)}\n${String(point.runs)} runs`;
      },
    },
    xAxis: {
      type: 'category',
      data: trend.map((point) => point.date),
      axisLine: { lineStyle: { color: colors.grid } },
      axisTick: { show: false },
      axisLabel: { color: colors.muted, hideOverlap: true },
    },
    yAxis: {
      type: 'value',
      min: 0,
      max: 100,
      axisLabel: { color: colors.muted, formatter: (value: number) => `${String(value)}%` },
      splitLine: { lineStyle: { color: colors.grid } },
    },
    series: [
      {
        name: 'Pass rate',
        type: 'line',
        data: trend.map((point) => (point.passRate === null ? null : Math.round(point.passRate * 1000) / 10)),
        connectNulls: false,
        symbol: 'circle',
        symbolSize: 8,
        showSymbol: true,
        itemStyle: { color: colors.line, borderColor: colors.surface, borderWidth: 2 },
        lineStyle: { color: colors.line, width: 2 },
      },
    ],
  };
}
