import type { ChartOptions } from '@/lib/charts';

/** Colors read from the theme tokens, so the chart follows light and dark. */
export type AgeColors = {
  bar: string;
  old: string;
  text: string;
  muted: string;
  grid: string;
  surface: string;
};

export const ageLabels: Record<string, string> = {
  under1d: 'Under 1 day',
  '1to3d': '1 to 3 days',
  '3to7d': '3 to 7 days',
  '7to30d': '7 to 30 days',
  over30d: 'Over 30 days',
};

/** Ranges from which an open pull request counts as old: drawn in the warning color. */
const OLD = new Set(['7to30d', 'over30d']);

type TooltipParam = { dataIndex?: number };

/** Open pull requests by age (F-043): one bar per range, youngest first; the old ranges stand out. */
export function ageChartOptions(ages: { bucket: string; count: number }[], colors: AgeColors): ChartOptions {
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
        const age = first?.dataIndex === undefined ? undefined : ages[first.dataIndex];
        return age === undefined ? '' : `${ageLabels[age.bucket] ?? age.bucket}\n${String(age.count)} open`;
      },
    },
    xAxis: {
      type: 'category',
      data: ages.map((age) => ageLabels[age.bucket] ?? age.bucket),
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
        name: 'Open pull requests',
        type: 'bar',
        barMaxWidth: 48,
        data: ages.map((age) => ({
          value: age.count,
          itemStyle: { color: OLD.has(age.bucket) ? colors.old : colors.bar, borderRadius: [4, 4, 0, 0] },
        })),
      },
    ],
  };
}
