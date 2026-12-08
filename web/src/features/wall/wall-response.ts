import { areaName, formatMs, type PlatformArea, type PlatformPoint } from '@/features/platform/api';
import { bucketLabel, type ResponseColors } from '@/features/platform/response-chart-options';
import type { ChartOptions } from '@/lib/charts';

// The response-time chart drawn for the wall (F-097): read from across a room, never touched.

/** Whether the window has any response time to draw: at least one interval with a p95. */
export function hasResponseData(points: PlatformPoint[]): boolean {
  return points.some((point) => point.p95Ms !== null);
}

/**
 * The chart's numbers in words, for screen readers and the chart's label: the latest p95 and p50, and the highest
 * p95 in the window with when it was.
 */
export function responseSummary(points: PlatformPoint[]): string {
  const measured = points.filter((point) => point.p95Ms !== null);
  const latest = measured.at(-1);
  if (latest === undefined) {
    return 'Response time, last 24 h: no checks yet.';
  }
  const highest = measured.reduce((top, point) => ((point.p95Ms ?? 0) > (top.p95Ms ?? 0) ? point : top));
  return `Response time, last 24 h: now p95 ${formatMs(latest.p95Ms)}, p50 ${formatMs(latest.p50Ms)}; highest p95 ${formatMs(highest.p95Ms)} at ${bucketLabel(highest.start, false)}.`;
}

/** The slowest API areas by p95, those that answered at least once, slowest first. */
export function slowestAreas(areas: PlatformArea[], count = 3): PlatformArea[] {
  return areas
    .filter((area) => area.requests > 0 && area.p95Ms !== null)
    .sort((a, b) => (b.p95Ms ?? 0) - (a.p95Ms ?? 0) || areaName(a.area).localeCompare(areaName(b.area)))
    .slice(0, count);
}

/**
 * p50 and p95 over the last 24 hours, drawn for a wall: thick lines, labels `fontPx` high, no tooltip, legend
 * clicks, or animation, and nothing that reacts to a pointer.
 */
export function wallResponseOptions(
  points: PlatformPoint[],
  colors: ResponseColors,
  fontPx: number,
): ChartOptions {
  const lineWidth = Math.max(3, Math.round(fontPx / 4));
  const label = { color: colors.muted, fontSize: fontPx };
  const line = (name: 'p50' | 'p95', color: string, data: (number | null)[]) => ({
    name,
    type: 'line',
    silent: true,
    showSymbol: false,
    connectNulls: false,
    emphasis: { disabled: true },
    lineStyle: { color, width: lineWidth },
    itemStyle: { color },
    data,
  });
  return {
    animation: false,
    textStyle: { fontFamily: 'Inter Variable, ui-sans-serif, system-ui, sans-serif', color: colors.text },
    grid: { left: 4, right: 8, top: Math.round(fontPx * 2), bottom: 4, containLabel: true },
    legend: {
      top: 0,
      right: 0,
      selectedMode: false,
      itemWidth: fontPx * 1.5,
      itemHeight: lineWidth,
      textStyle: { color: colors.muted, fontSize: fontPx },
    },
    tooltip: { show: false },
    xAxis: {
      type: 'category',
      data: points.map((point) => bucketLabel(point.start, false)),
      axisLine: { lineStyle: { color: colors.grid } },
      axisTick: { show: false },
      axisLabel: { ...label, hideOverlap: true },
    },
    yAxis: {
      type: 'value',
      splitNumber: 3,
      axisLabel: { ...label, formatter: (value: number) => formatMs(value) },
      splitLine: { lineStyle: { color: colors.grid } },
    },
    series: [
      line(
        'p50',
        colors.p50,
        points.map((point) => point.p50Ms),
      ),
      line(
        'p95',
        colors.p95,
        points.map((point) => point.p95Ms),
      ),
    ],
  };
}
