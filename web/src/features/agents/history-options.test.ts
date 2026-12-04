import { describe, expect, it } from 'vitest';

import type { AgentLoadResponse, AgentTimelineResponse } from './history-api';
import { LOAD_TOP, loadOptions, stateLines, timelineOptions, type HistoryColors } from './history-options';

/** The item at an index, failing the test when there is none. */
function nth<T>(items: readonly T[], index: number): T {
  const item = items[index];
  if (item === undefined) {
    throw new Error(`no item at ${String(index)}`);
  }
  return item;
}

const colors: HistoryColors = {
  busy: '#010101',
  idle: '#020202',
  offline: '#030303',
  disabled: '#040404',
  text: '#000000',
  muted: '#555555',
  grid: '#dddddd',
  surface: '#ffffff',
};

const timeline: AgentTimelineResponse = {
  connectionId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa',
  range: '1h',
  poolId: null,
  sliceSeconds: 300,
  from: '2026-11-17T09:00:00Z',
  to: '2026-11-17T09:10:00Z',
  asOf: '2026-11-17T09:06:00Z',
  slices: [
    { start: '2026-11-17T09:00:00Z', busy: null, idle: null, offline: null, disabled: null },
    { start: '2026-11-17T09:05:00Z', busy: 2.5, idle: 1, offline: 0, disabled: 0.5 },
  ],
};

type Series = {
  name: string;
  stack: string;
  data: [number, number | null][];
  connectNulls: boolean;
  areaStyle: { color: string };
};

describe('agents history chart options (F-084)', () => {
  it('stacks the four states in the donut order and colors, leaving empty slices as gaps', () => {
    const series = (timelineOptions(timeline, colors) as { series: Series[] }).series;

    expect(series.map((entry) => entry.name)).toEqual(['Busy', 'Idle', 'Offline', 'Disabled']);
    expect(series.map((entry) => entry.areaStyle.color)).toEqual([
      '#010101',
      '#020202',
      '#030303',
      '#040404',
    ]);
    expect(new Set(series.map((entry) => entry.stack))).toEqual(new Set(['agents']));
    expect(series.every((entry) => !entry.connectNulls)).toBe(true);
    expect(nth(series, 0).data).toEqual([
      [Date.parse('2026-11-17T09:00:00Z'), null],
      [Date.parse('2026-11-17T09:05:00Z'), 2.5],
    ]);
  });

  it('describes a slice in text, or says it was not collected', () => {
    expect(stateLines(nth(timeline.slices, 1))).toEqual([
      'Busy: 2.5',
      'Idle: 1',
      'Offline: 0',
      'Disabled: 0.5',
    ]);
    expect(stateLines(nth(timeline.slices, 0))).toEqual(['Not collected']);
  });

  it('draws at most the top agents, the busiest at the top, each bar labelled with its number', () => {
    const load: AgentLoadResponse = {
      connectionId: timeline.connectionId,
      range: '24h',
      poolId: null,
      from: '2026-11-16T10:00:00Z',
      to: '2026-11-17T10:00:00Z',
      jobs: 0,
      notRecorded: 0,
      agents: Array.from({ length: 20 }, (_, i) => ({
        poolId: 1,
        poolName: 'Linux',
        agentId: i + 1,
        agentName: `agent-${String(i + 1)}`,
        jobs: 100 - i,
        busyShare: null,
      })),
    };

    const options = loadOptions(load, colors) as {
      yAxis: { data: string[] };
      series: { data: number[]; label: { show: boolean } }[];
    };

    expect(options.yAxis.data).toHaveLength(LOAD_TOP);
    // ECharts draws categories bottom up, so the last is the top bar.
    expect(options.yAxis.data.at(-1)).toBe('agent-1');
    expect(nth(options.series, 0).data.at(-1)).toBe(100);
    expect(nth(options.series, 0).label.show).toBe(true);
  });
});
