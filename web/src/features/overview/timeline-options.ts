import type { ChartOptions } from '@/lib/charts';

import type { TimelinePoint } from './api';

// The Overview's live charts (F-070): activity lines, results per minute as bars, and the tiles' sparklines.

/** Colors read from the theme tokens, so the charts follow light and dark. */
export type TimelineColors = {
  queued: string;
  busy: string;
  idle: string;
  offline: string;
  running: string;
  wait: string;
  succeeded: string;
  failed: string;
  text: string;
  muted: string;
  grid: string;
  surface: string;
};

/** A minute as the viewer's local time, hours and minutes. */
export function minuteLabel(minute: string): string {
  return new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit' }).format(new Date(minute));
}

/** The activity series in the order the chart and its table show them. */
export const activitySeries = [
  { key: 'queued', name: 'Queued' },
  { key: 'busy', name: 'Busy agents' },
  { key: 'idle', name: 'Idle agents' },
  { key: 'offline', name: 'Offline agents' },
  { key: 'running', name: 'Running' },
] as const;

/** Moves eased into place as a new minute arrives; nothing moves under reduced motion. */
function motion(reducedMotion: boolean) {
  return reducedMotion
    ? { animation: false }
    : {
        animation: true,
        animationDuration: 400,
        animationDurationUpdate: 700,
        animationEasingUpdate: 'cubicOut' as const,
      };
}

type TooltipParam = { dataIndex?: number };

function axisBase(points: TimelinePoint[], colors: TimelineColors) {
  return {
    textStyle: { fontFamily: 'Inter Variable, ui-sans-serif, system-ui, sans-serif', color: colors.text },
    xAxis: {
      type: 'category',
      boundaryGap: true,
      data: points.map((point) => minuteLabel(point.minute)),
      axisLine: { lineStyle: { color: colors.grid } },
      axisTick: { show: false },
      axisLabel: { color: colors.muted, hideOverlap: true },
    },
  };
}

function tooltip(colors: TimelineColors, format: (index: number) => string) {
  return {
    trigger: 'axis',
    // Drawn inside the chart: no HTML is injected into the page (the CSP allows no inline styles).
    renderMode: 'richText',
    backgroundColor: colors.surface,
    borderColor: colors.grid,
    textStyle: { color: colors.text },
    formatter: (params: TooltipParam | TooltipParam[]) => {
      const first = Array.isArray(params) ? params[0] : params;
      return first?.dataIndex === undefined ? '' : format(first.dataIndex);
    },
  };
}

const show = (value: number | null) => (value === null ? 'no data' : String(value));

/** Queued, agents, and running as lines over the minutes, with the p95 wait (minutes) on its own axis; gaps stay gaps. */
export function activityOptions(
  points: TimelinePoint[],
  colors: TimelineColors,
  reducedMotion: boolean,
): ChartOptions {
  const color: Record<(typeof activitySeries)[number]['key'], string> = {
    queued: colors.queued,
    busy: colors.busy,
    idle: colors.idle,
    offline: colors.offline,
    running: colors.running,
  };
  return {
    ...motion(reducedMotion),
    ...axisBase(points, colors),
    grid: { left: 8, right: 16, top: 40, bottom: 8, containLabel: true },
    legend: { top: 0, textStyle: { color: colors.text }, icon: 'roundRect' },
    tooltip: tooltip(colors, (index) => {
      const point = points[index];
      if (point === undefined) {
        return '';
      }
      const lines = activitySeries.map((series) => `${series.name}: ${show(point[series.key])}`);
      const wait =
        point.p95WaitSeconds === null ? 'no jobs started' : `${(point.p95WaitSeconds / 60).toFixed(1)} min`;
      return [minuteLabel(point.minute), ...lines, `p95 wait: ${wait}`].join('\n');
    }),
    yAxis: [
      {
        type: 'value',
        minInterval: 1,
        axisLabel: { color: colors.muted },
        splitLine: { lineStyle: { color: colors.grid } },
      },
      {
        type: 'value',
        name: 'min',
        nameTextStyle: { color: colors.muted },
        axisLabel: { color: colors.muted },
        splitLine: { show: false },
      },
    ],
    series: [
      ...activitySeries.map((series) => ({
        type: 'line',
        name: series.name,
        smooth: true,
        showSymbol: false,
        connectNulls: false,
        lineStyle: { color: color[series.key], width: 2 },
        itemStyle: { color: color[series.key] },
        areaStyle: series.key === 'busy' ? { color: color.busy, opacity: 0.12 } : undefined,
        data: points.map((point) => point[series.key]),
      })),
      {
        type: 'line',
        name: 'p95 wait',
        yAxisIndex: 1,
        smooth: true,
        showSymbol: false,
        connectNulls: false,
        lineStyle: { color: colors.wait, width: 2, type: 'dashed' },
        itemStyle: { color: colors.wait },
        data: points.map((point) =>
          point.p95WaitSeconds === null ? null : Math.round((point.p95WaitSeconds / 60) * 10) / 10,
        ),
      },
    ],
  };
}

/** Runs finished per minute: succeeded and failed bars stacked, the newest minute filling as runs finish. */
export function resultsOptions(
  points: TimelinePoint[],
  colors: TimelineColors,
  reducedMotion: boolean,
): ChartOptions {
  return {
    ...motion(reducedMotion),
    ...axisBase(points, colors),
    grid: { left: 8, right: 16, top: 40, bottom: 8, containLabel: true },
    legend: { top: 0, textStyle: { color: colors.text }, icon: 'roundRect' },
    tooltip: tooltip(colors, (index) => {
      const point = points[index];
      return point === undefined
        ? ''
        : `${minuteLabel(point.minute)}\nSucceeded: ${show(point.succeeded)}\nFailed: ${show(point.failed)}`;
    }),
    yAxis: {
      type: 'value',
      minInterval: 1,
      axisLabel: { color: colors.muted },
      splitLine: { lineStyle: { color: colors.grid } },
    },
    series: [
      {
        type: 'bar',
        name: 'Succeeded',
        stack: 'runs',
        barMaxWidth: 14,
        itemStyle: { color: colors.succeeded },
        data: points.map((point) => point.succeeded),
      },
      {
        type: 'bar',
        name: 'Failed',
        stack: 'runs',
        barMaxWidth: 14,
        itemStyle: { color: colors.failed, borderRadius: [3, 3, 0, 0] },
        data: points.map((point) => point.failed),
      },
    ],
  };
}

/** A tile's sparkline: one line, no axes, gaps kept. */
export function sparklineOptions({
  values,
  minutes,
  format,
  color,
  colors,
  reducedMotion,
}: {
  values: (number | null)[];
  minutes: string[];
  format: (value: number) => string;
  color: string;
  colors: Pick<TimelineColors, 'text' | 'grid' | 'surface'>;
  reducedMotion: boolean;
}): ChartOptions {
  return {
    ...motion(reducedMotion),
    grid: { left: 2, right: 2, top: 4, bottom: 4 },
    // The minute and its value on hover, like the Live charts.
    tooltip: {
      trigger: 'axis',
      renderMode: 'richText',
      backgroundColor: colors.surface,
      borderColor: colors.grid,
      textStyle: { color: colors.text },
      axisPointer: { type: 'line', lineStyle: { color: colors.grid } },
      formatter: (params: TooltipParam | TooltipParam[]) => {
        const first = Array.isArray(params) ? params[0] : params;
        const index = first?.dataIndex;
        if (index === undefined) {
          return '';
        }
        const minute = minutes[index];
        const value = values[index] ?? null;
        return `${minute === undefined ? '' : minuteLabel(minute)} · ${value === null ? 'no data' : format(value)}`;
      },
    },
    xAxis: { type: 'category', show: false, data: values.map((_, index) => index) },
    yAxis: { type: 'value', show: false, scale: true },
    series: [
      {
        type: 'line',
        smooth: true,
        showSymbol: false,
        connectNulls: false,
        lineStyle: { color, width: 2 },
        areaStyle: { color, opacity: 0.15 },
        data: values,
      },
    ],
  };
}

/**
 * The value now against an hour ago: the average of the last 15 minutes against the first 15 of the hour,
 * gaps left out; null when either has no data.
 */
export function hourChange(values: (number | null)[]): { before: number; now: number } | null {
  const average = (part: (number | null)[]) => {
    const known = part.filter((value): value is number => value !== null);
    return known.length === 0 ? null : known.reduce((sum, value) => sum + value, 0) / known.length;
  };
  const before = average(values.slice(0, 15));
  const now = average(values.slice(-15));
  return before === null || now === null ? null : { before, now };
}

/** Whether the viewer asked for reduced motion (false where it cannot be known). */
export function prefersReducedMotion(): boolean {
  return (
    typeof window.matchMedia === 'function' && window.matchMedia('(prefers-reduced-motion: reduce)').matches
  );
}
