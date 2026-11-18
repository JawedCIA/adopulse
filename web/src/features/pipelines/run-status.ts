import type { RunningPipeline } from './api';

/**
 * How a run is doing against its typical time (F-032): stuck (the server's rule: more than twice its
 * typical time), over its typical time, on time, or no history yet (no typical time).
 */
export type RunStatus = 'stuck' | 'over' | 'onTime' | 'noHistory';

export function runStatus(run: RunningPipeline, elapsed: number | null): RunStatus {
  if (run.stuck) {
    return 'stuck';
  }
  if (run.typicalSeconds === null) {
    return 'noHistory';
  }
  return elapsed !== null && elapsed > run.typicalSeconds ? 'over' : 'onTime';
}

export type RunSummary = {
  running: number;
  stuck: number;
  overTypical: number;
  longestSeconds: number | null;
};

/** The summary tiles: how many run, how many are stuck or over their typical time, and the longest. */
export function summarize(
  runs: RunningPipeline[],
  elapsedOf: (run: RunningPipeline) => number | null,
): RunSummary {
  const statuses = runs.map((run) => runStatus(run, elapsedOf(run)));
  const elapsed = runs.map(elapsedOf).filter((value): value is number => value !== null);
  return {
    running: runs.length,
    stuck: statuses.filter((status) => status === 'stuck').length,
    overTypical: statuses.filter((status) => status === 'over').length,
    longestSeconds: elapsed.length === 0 ? null : Math.max(...elapsed),
  };
}

/** Runs that need attention: stuck ones first, then those furthest over their typical time. */
export function attentionRuns(
  runs: RunningPipeline[],
  elapsedOf: (run: RunningPipeline) => number | null,
): RunningPipeline[] {
  const ratio = (run: RunningPipeline) => {
    const elapsed = elapsedOf(run);
    return elapsed === null || run.typicalSeconds === null || run.typicalSeconds === 0
      ? 0
      : elapsed / run.typicalSeconds;
  };
  return runs
    .filter((run) => {
      const status = runStatus(run, elapsedOf(run));
      return status === 'stuck' || status === 'over';
    })
    .sort((a, b) => Number(b.stuck) - Number(a.stuck) || ratio(b) - ratio(a));
}
