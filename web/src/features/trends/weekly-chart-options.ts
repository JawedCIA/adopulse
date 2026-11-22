import type { ChartOptions } from '@/lib/charts';

/** Colors read from the theme tokens, so the chart follows light and dark. */
export type WeeklyColors = { series: string; text: string; muted: string; grid: string; surface: string };

type TooltipParam = { dataIndex?: number };

/** One weekly measure (F-060): bars for counts, a line for rates and times, with gaps where there is nothing. */
export function weeklyChartOptions(
  weeks: string[],
  values: (number | null)[],
  kind: 'bar' | 'line',
  format: (value: number | null) => string,
  colors: WeeklyColors,
): ChartOptions {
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
        const index = first?.dataIndex;
        return index === undefined ? '' : `Week of ${weeks[index] ?? ''}\n${format(values[index] ?? null)}`;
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
      axisLabel: { color: colors.muted },
      splitLine: { lineStyle: { color: colors.grid } },
    },
    series: [
      kind === 'bar'
        ? {
            type: 'bar',
            barMaxWidth: 28,
            itemStyle: { color: colors.series, borderRadius: [4, 4, 0, 0] },
            data: values,
          }
        : {
            type: 'line',
            connectNulls: false,
            showSymbol: true,
            lineStyle: { color: colors.series, width: 2 },
            itemStyle: { color: colors.series },
            data: values,
          },
    ],
  };
}
