import { describe, expect, it } from 'vitest';

import type { RunningPipeline } from './api';
import { attentionRuns, runStatus, summarize } from './run-status';

function run(overrides: Partial<RunningPipeline> = {}): RunningPipeline {
  return {
    collection: 'DefaultCollection',
    project: 'Platform',
    definitionId: 7,
    pipelineName: 'Platform CI',
    buildId: 1,
    buildNumber: '1',
    startTime: null,
    elapsedSeconds: 300,
    typicalSeconds: 600,
    stuck: false,
    url: 'https://ado.example.local/x',
    stages: [],
    ...overrides,
  };
}

describe('runStatus', () => {
  it.each([
    [run({ stuck: true, elapsedSeconds: 1300 }), 'stuck'],
    [run({ elapsedSeconds: 601 }), 'over'],
    [run({ elapsedSeconds: 600 }), 'onTime'],
    [run({ typicalSeconds: null, elapsedSeconds: 5000 }), 'noHistory'],
  ])('classifies %o as %s', (item, status) => {
    expect(runStatus(item, item.elapsedSeconds)).toBe(status);
  });
});

describe('summarize', () => {
  it('counts running, stuck, and over typical runs and finds the longest', () => {
    const runs = [
      run({ buildId: 1, stuck: true, elapsedSeconds: 2700 }),
      run({ buildId: 2, elapsedSeconds: 700 }),
      run({ buildId: 3, elapsedSeconds: 100 }),
      run({ buildId: 4, typicalSeconds: null, elapsedSeconds: 50 }),
    ];

    expect(summarize(runs, (item) => item.elapsedSeconds)).toEqual({
      running: 4,
      stuck: 1,
      overTypical: 1,
      longestSeconds: 2700,
    });
  });

  it('has no longest run when nothing is running', () => {
    expect(summarize([], () => null)).toEqual({ running: 0, stuck: 0, overTypical: 0, longestSeconds: null });
  });
});

describe('attentionRuns', () => {
  it('lists stuck runs first, then the furthest over their typical time', () => {
    const runs = [
      run({ buildId: 1, elapsedSeconds: 900 }),
      run({ buildId: 2, elapsedSeconds: 1100 }),
      // Stuck by the server's rule but only a little over this typical time: it still comes first.
      run({ buildId: 3, stuck: true, elapsedSeconds: 1300, typicalSeconds: 1200 }),
      run({ buildId: 4, elapsedSeconds: 100 }),
      run({ buildId: 5, typicalSeconds: null, elapsedSeconds: 9000 }),
    ];

    expect(attentionRuns(runs, (item) => item.elapsedSeconds).map((item) => item.buildId)).toEqual([3, 2, 1]);
  });
});
