import type { ChartOptions } from '@/lib/charts';
import { sliceLabel } from '@/features/queue/wait-chart-options';

import { capacityOrder } from './capacity-options';
import type { AgentLoad, AgentLoadResponse, AgentTimelineResponse, AgentTimelineSlice } from './history-api';

/** The capacity donut's state colors plus the axis colors, read from the theme tokens. */
export type HistoryColors = {
  busy: string;
  idle: string;
  offline: string;
  disabled: string;
  text: string;
  muted: string;
  grid: string;
  surface: string;
};

/** How many agents the load chart shows; the table lists every one. */
export const LOAD_TOP = 15;

const font = 'Inter Variable, ui-sans-serif, system-ui, sans-serif';

type TooltipParam = { value?: [number, number | null]; axisValue?: number };

/**
 * Agents over time (F-084): busy, idle, offline, and disabled agents stacked per slice, in the donut's colors and
 * order, so the stack's height is the number of agents. A slice without a snapshot is a gap, never zero.
 */
export function timelineOptions(data: AgentTimelineResponse, colors: HistoryColors): ChartOptions {
  return {
    animation: false,
    textStyle: { fontFamily: font, color: colors.text },
    grid: { left: 8, right: 16, top: 40, bottom: 8, containLabel: true },
    legend: {
      data: capacityOrder.map((state) => state.name),
      top: 0,
      left: 0,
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
        timelineTooltip(data, Array.isArray(params) ? params : [params]),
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
      minInterval: 1,
      axisLabel: { color: colors.muted },
      splitLine: { lineStyle: { color: colors.grid } },
    },
    series: capacityOrder.map((state) => ({
      name: state.name,
      type: 'line',
      stack: 'agents',
      data: data.slices.map((slice): [number, number | null] => [Date.parse(slice.start), slice[state.key]]),
      connectNulls: false,
      showSymbol: false,
      lineStyle: { color: colors[state.key], width: 1.5 },
      itemStyle: { color: colors[state.key] },
      areaStyle: { color: colors[state.key], opacity: 0.35 },
      emphasis: { focus: 'series' },
    })),
  };
}

function timelineTooltip(data: AgentTimelineResponse, params: TooltipParam[]): string {
  const at = params[0]?.value?.[0] ?? params[0]?.axisValue;
  const slice = data.slices.find((candidate) => Date.parse(candidate.start) === at);
  if (at === undefined || slice === undefined) {
    return '';
  }
  return [sliceLabel(at, data.sliceSeconds), ...stateLines(slice)].join('\n');
}

/** "Busy: 12.5" per state, or a single line when the slice has no snapshot. */
export function stateLines(slice: AgentTimelineSlice): string[] {
  if (slice.busy === null) {
    return ['Not collected'];
  }
  return capacityOrder.map((state) => `${state.name}: ${formatAverage(slice[state.key])}`);
}

export function formatAverage(value: number | null): string {
  return value === null ? '–' : value.toLocaleString(undefined, { maximumFractionDigits: 1 });
}

export function formatShare(share: number | null): string {
  return share === null ? '–' : `${String(Math.round(share * 100))}%`;
}

/** The agents with most jobs, most first; ties by name, as the endpoint sorts them. */
export function topAgents(data: AgentLoadResponse): AgentLoad[] {
  return data.agents.slice(0, LOAD_TOP);
}

/**
 * Load per agent (F-084): one horizontal bar per agent, jobs taken, most at the top. The bar's label carries the
 * number, so the value never depends on color.
 */
export function loadOptions(data: AgentLoadResponse, colors: HistoryColors): ChartOptions {
  // ECharts draws a category axis bottom up; reversed so the busiest agent is at the top.
  const agents = [...topAgents(data)].reverse();
  return {
    animation: false,
    textStyle: { fontFamily: font, color: colors.text },
    grid: { left: 8, right: 40, top: 8, bottom: 8, containLabel: true },
    tooltip: {
      trigger: 'axis',
      axisPointer: { type: 'shadow' },
      renderMode: 'richText',
      backgroundColor: colors.surface,
      borderColor: colors.grid,
      textStyle: { color: colors.text },
      formatter: (params: { dataIndex?: number } | { dataIndex?: number }[]) => {
        const first = Array.isArray(params) ? params[0] : params;
        const agent = first?.dataIndex === undefined ? undefined : agents[first.dataIndex];
        return agent === undefined
          ? ''
          : [
              agent.agentName,
              `Pool: ${agent.poolName}`,
              `Jobs: ${String(agent.jobs)}`,
              `Busy: ${formatShare(agent.busyShare)}`,
            ].join('\n');
      },
    },
    xAxis: {
      type: 'value',
      min: 0,
      minInterval: 1,
      axisLabel: { color: colors.muted },
      splitLine: { lineStyle: { color: colors.grid } },
    },
    yAxis: {
      type: 'category',
      data: agents.map((agent) => agent.agentName),
      axisLine: { lineStyle: { color: colors.grid } },
      axisTick: { show: false },
      axisLabel: { color: colors.text },
    },
    series: [
      {
        name: 'Jobs',
        type: 'bar',
        data: agents.map((agent) => agent.jobs),
        barMaxWidth: 18,
        itemStyle: { color: colors.busy, borderRadius: [0, 4, 4, 0] },
        label: { show: true, position: 'right', color: colors.text },
      },
    ],
  };
}
