import type { ChartOptions } from '@/lib/charts';

import { formatMs, type PlatformPoint } from './api';

/** Colors read from the theme tokens, so the chart follows light and dark. */
export type ResponseColors = {
  p50: string;
  p95: string;
  text: string;
  muted: string;
  grid: string;
  surface: string;
};

type TooltipParam = { dataIndex?: number };

/** Time label for a bucket start: the time of day, with the date for the 7-day window. */
export function bucketLabel(start: string, withDate: boolean): string {
  const date = new Date(start);
  return withDate
    ? date.toLocaleString(undefined, { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' })
    : date.toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });
}

/** Response time over the window (F-051): p50 and p95 lines, with gaps where nothing was sent. */
export function responseChartOptions(
  points: PlatformPoint[],
  colors: ResponseColors,
  withDate: boolean,
): ChartOptions {
  return {
    animation: false,
    textStyle: { fontFamily: 'Inter Variable, ui-sans-serif, system-ui, sans-serif', color: colors.text },
    grid: { left: 8, right: 16, top: 32, bottom: 8, containLabel: true },
    legend: { top: 0, right: 0, textStyle: { color: colors.muted } },
    tooltip: {
      trigger: 'axis',
      // Drawn inside the chart: no HTML is injected into the page (the CSP allows no inline styles).
      renderMode: 'richText',
      backgroundColor: colors.surface,
      borderColor: colors.grid,
      textStyle: { color: colors.text },
      formatter: (params: TooltipParam | TooltipParam[]) => {
        const first = Array.isArray(params) ? params[0] : params;
        const point = first?.dataIndex === undefined ? undefined : points[first.dataIndex];
        return point === undefined
          ? ''
          : `${bucketLabel(point.start, withDate)}\np50 ${formatMs(point.p50Ms)}, p95 ${formatMs(point.p95Ms)}\n${String(point.requests)} requests, ${String(point.errors)} failed`;
      },
    },
    xAxis: {
      type: 'category',
      data: points.map((point) => bucketLabel(point.start, withDate)),
      axisLine: { lineStyle: { color: colors.grid } },
      axisTick: { show: false },
      axisLabel: { color: colors.muted, hideOverlap: true },
    },
    yAxis: {
      type: 'value',
      name: 'ms',
      nameTextStyle: { color: colors.muted },
      axisLabel: { color: colors.muted },
      splitLine: { lineStyle: { color: colors.grid } },
    },
    series: [
      {
        name: 'p50',
        type: 'line',
        showSymbol: false,
        connectNulls: false,
        lineStyle: { color: colors.p50, width: 2 },
        itemStyle: { color: colors.p50 },
        data: points.map((point) => point.p50Ms),
      },
      {
        name: 'p95',
        type: 'line',
        showSymbol: false,
        connectNulls: false,
        lineStyle: { color: colors.p95, width: 2 },
        itemStyle: { color: colors.p95 },
        data: points.map((point) => point.p95Ms),
      },
    ],
  };
}
