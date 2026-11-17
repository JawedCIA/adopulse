import type { ChartOptions } from '@/lib/charts';

import type { WaitsResponse } from './api';
import { formatWait } from './format';

/** Colors read from the theme tokens, so the chart follows light and dark. */
export type ChartColors = {
  p50: string;
  p95: string;
  text: string;
  muted: string;
  grid: string;
  surface: string;
};

export const P50_NAME = 'Median (p50)';
export const P95_NAME = '95th percentile (p95)';

type TooltipParam = { seriesName?: string; value?: [number, number | null]; axisValue?: number };

/**
 * The wait chart (F-031): p50 and p95 per slice on one time axis, one value axis in seconds. p95 is
 * dashed so the two lines differ by more than color. Empty slices are gaps, never zero.
 */
export function waitChartOptions(data: WaitsResponse, colors: ChartColors): ChartOptions {
  const points = (pick: (slice: WaitsResponse['slices'][number]) => number | null) =>
    data.slices.map((slice): [number, number | null] => [Date.parse(slice.start), pick(slice)]);
  const line = (name: string, color: string, dashed: boolean, values: [number, number | null][]) => ({
    name,
    type: 'line',
    data: values,
    connectNulls: false,
    symbol: 'circle',
    symbolSize: 8,
    showSymbol: true,
    itemStyle: { color, borderColor: colors.surface, borderWidth: 2 },
    lineStyle: { color, type: dashed ? 'dashed' : 'solid', width: 2 },
    emphasis: { focus: 'series' },
  });

  return {
    animation: false,
    textStyle: { fontFamily: 'Inter Variable, ui-sans-serif, system-ui, sans-serif', color: colors.text },
    grid: { left: 8, right: 16, top: 40, bottom: 8, containLabel: true },
    legend: {
      data: [P50_NAME, P95_NAME],
      top: 0,
      left: 0,
      itemWidth: 24,
      textStyle: { color: colors.text },
    },
    tooltip: {
      trigger: 'axis',
      // Drawn inside the chart: no HTML is injected into the page (the CSP allows no inline styles).
      renderMode: 'richText',
      backgroundColor: colors.surface,
      borderColor: colors.grid,
      textStyle: { color: colors.text },
      formatter: (params: TooltipParam | TooltipParam[]) =>
        tooltipText(data, Array.isArray(params) ? params : [params]),
    },
    xAxis: {
      type: 'time',
      min: Date.parse(data.from),
      max: Date.parse(data.to),
      axisLine: { lineStyle: { color: colors.grid } },
      axisTick: { show: false },
      axisLabel: { color: colors.muted, hideOverlap: true },
      splitLine: { show: false },
    },
    yAxis: {
      type: 'value',
      min: 0,
      axisLabel: { color: colors.muted, formatter: (value: number) => formatWait(value) },
      splitLine: { lineStyle: { color: colors.grid } },
    },
    series: [
      line(
        P50_NAME,
        colors.p50,
        false,
        points((slice) => slice.p50Seconds),
      ),
      line(
        P95_NAME,
        colors.p95,
        true,
        points((slice) => slice.p95Seconds),
      ),
    ],
  };
}

function tooltipText(data: WaitsResponse, params: TooltipParam[]): string {
  const at = params[0]?.value?.[0] ?? params[0]?.axisValue;
  const slice = data.slices.find((candidate) => Date.parse(candidate.start) === at);
  if (at === undefined || slice === undefined) {
    return '';
  }
  const lines = [sliceLabel(at, data.sliceSeconds), `Jobs: ${String(slice.jobs)}`];
  if (slice.p50Seconds !== null && slice.p95Seconds !== null) {
    lines.push(
      `${P50_NAME}: ${formatWait(slice.p50Seconds)}`,
      `${P95_NAME}: ${formatWait(slice.p95Seconds)}`,
    );
  }
  return lines.join('\n');
}

/** "17 Nov, 09:05 – 09:10" in the viewer's time zone. */
export function sliceLabel(start: number, sliceSeconds: number): string {
  const end = start + sliceSeconds * 1000;
  const day = new Intl.DateTimeFormat(undefined, { day: 'numeric', month: 'short' });
  const time = new Intl.DateTimeFormat(undefined, { hour: '2-digit', minute: '2-digit' });
  return `${day.format(start)}, ${time.format(start)} – ${time.format(end)}`;
}
