import { describe, expect, it } from 'vitest';

import type { PlatformArea, PlatformPoint } from '@/features/platform/api';
import { bucketLabel } from '@/features/platform/response-chart-options';

import { hasResponseData, responseSummary, slowestAreas, wallResponseOptions } from './wall-response';

const colors = { p50: '#1', p95: '#2', text: '#3', muted: '#4', grid: '#5', surface: '#6' };

function point(hour: number, p50Ms: number | null, p95Ms: number | null): PlatformPoint {
  return {
    start: `2026-12-08T${String(hour).padStart(2, '0')}:00:00Z`,
    requests: p95Ms === null ? 0 : 10,
    errors: 0,
    p50Ms,
    p95Ms,
    availability: p95Ms === null ? null : 1,
  };
}

function area(name: string, requests: number, p95Ms: number | null): PlatformArea {
  return {
    area: name,
    requests,
    errors: 0,
    errorRate: 0,
    throttled: 0,
    circuitOpen: 0,
    p50Ms: p95Ms,
    p95Ms,
    maxMs: p95Ms,
  };
}

const day = [point(9, 80, 200), point(10, null, null), point(11, 90, 1200), point(12, 70, 240)];

describe('the wall response-time chart', () => {
  it('draws p50 and p95 with thick lines and large labels', () => {
    const options = wallResponseOptions(day, colors, 24) as {
      series: { name: string; lineStyle: { width: number }; data: (number | null)[] }[];
      xAxis: { axisLabel: { fontSize: number } };
      yAxis: { axisLabel: { fontSize: number } };
      legend: { textStyle: { fontSize: number } };
    };

    expect(options.series.map((series) => series.name)).toEqual(['p50', 'p95']);
    expect(options.series[1]?.data).toEqual([200, null, 1200, 240]);
    expect(options.series.every((series) => series.lineStyle.width >= 3)).toBe(true);
    expect(options.xAxis.axisLabel.fontSize).toBe(24);
    expect(options.yAxis.axisLabel.fontSize).toBe(24);
    expect(options.legend.textStyle.fontSize).toBe(24);
  });

  it('has no tooltip, no clickable legend, no animation, and nothing that reacts to a pointer', () => {
    const options = wallResponseOptions(day, colors, 16) as {
      animation: boolean;
      tooltip: { show: boolean };
      legend: { selectedMode: boolean };
      series: { silent: boolean; emphasis: { disabled: boolean } }[];
      toolbox?: unknown;
      dataZoom?: unknown;
    };

    expect(options.animation).toBe(false);
    expect(options.tooltip.show).toBe(false);
    expect(options.legend.selectedMode).toBe(false);
    expect(options.series.every((series) => series.silent && series.emphasis.disabled)).toBe(true);
    expect(options.toolbox).toBeUndefined();
    expect(options.dataZoom).toBeUndefined();
  });

  it('says the numbers in words: the latest p95 and p50, and the highest p95 with its time', () => {
    expect(responseSummary(day)).toBe(
      `Response time, last 24 h: now p95 240 ms, p50 70 ms; highest p95 1.2 s at ${bucketLabel(day[2]?.start ?? '', false)}.`,
    );
  });

  it('says when there are no checks yet', () => {
    const empty = [point(9, null, null)];

    expect(hasResponseData(empty)).toBe(false);
    expect(hasResponseData([])).toBe(false);
    expect(hasResponseData(day)).toBe(true);
    expect(responseSummary(empty)).toBe('Response time, last 24 h: no checks yet.');
  });
});

describe('the slowest areas', () => {
  it('takes the three slowest by p95 that answered, slowest first', () => {
    const areas = [
      area('build', 40, 300),
      area('git', 10, 900),
      area('test', 0, null),
      area('wit', 20, 1500),
      area('core', 5, 120),
    ];

    expect(slowestAreas(areas).map((item) => item.area)).toEqual(['wit', 'git', 'build']);
  });

  it('takes fewer when fewer answered', () => {
    expect(slowestAreas([area('build', 4, 300), area('git', 0, null)])).toHaveLength(1);
  });
});
