import type { ChartOptions } from '@/lib/charts';

import { formatBytes } from './api';

/** Colors read from the theme tokens, so the chart follows light and dark. */
export type DayColors = { bar: string; text: string; muted: string; grid: string; surface: string };

type Day = { date: string; attachments: number; bytes: number };
type TooltipParam = { dataIndex?: number };

/** Files attached per day of the window (F-041): one bar per UTC day. */
export function dayChartOptions(days: Day[], colors: DayColors): ChartOptions {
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
        const day = first?.dataIndex === undefined ? undefined : days[first.dataIndex];
        return day === undefined
          ? ''
          : `${day.date}\n${String(day.attachments)} files, ${formatBytes(day.bytes)}`;
      },
    },
    xAxis: {
      type: 'category',
      data: days.map((day) => day.date),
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
    series: [
      {
        name: 'Files attached',
        type: 'bar',
        barMaxWidth: 32,
        itemStyle: { color: colors.bar, borderRadius: [4, 4, 0, 0] },
        data: days.map((day) => day.attachments),
      },
    ],
  };
}
