import { describe, expect, it } from 'vitest';

import type { AlertItem } from '@/features/alerts/api';
import type { OverviewCheck } from '@/features/overview/api';

import {
  alertReason,
  bannerAt,
  emptyAttention,
  figureAlerts,
  nextAttention,
  problemsOf,
  type Problem,
} from './attention';

// F-086 criterion 6: what the attention banner shows, how it rotates, and "Resolved" for 60 s.

const check = (id: string, status: OverviewCheck['status'], reason: string | null = null): OverviewCheck => ({
  id,
  label: id === 'waitP95' ? 'Queue wait' : id === 'idleAgents' ? 'Idle agents' : id,
  status,
  value: '',
  reason,
});

const alert = (id: number, state: AlertItem['state'] = 'open'): AlertItem => ({
  id,
  condition: 'agentsOffline',
  rule: 'Agents offline',
  subject: `Pool ${String(id)}`,
  summary: '3 agents offline',
  state,
  openedAt: '2026-12-04T09:00:00Z',
  resolvedAt: null,
  acknowledgedAt: null,
  acknowledgedBy: null,
  note: null,
});

const queue: Problem = {
  key: 'check:waitP95',
  label: 'Queue wait',
  reason: '12 min, over 5 min',
  panel: 'wait',
};
const idle: Problem = {
  key: 'check:idleAgents',
  label: 'Idle agents',
  reason: 'No idle agents in Linux',
  panel: 'agents',
};

describe('problems', () => {
  it('takes checks in warning with their reason and open alerts with their title, and names the panel each affects', () => {
    const problems = problemsOf(
      [
        check('waitP95', 'warning', '12 min, over 5 min'),
        check('idleAgents', 'ok'),
        check('failedRuns', 'warning', '4 failed'),
        check('collector', 'unknown'),
      ],
      [alert(7), alert(8, 'acknowledged')],
    );

    expect(problems).toEqual([
      queue,
      { key: 'check:failedRuns', label: 'failedRuns', reason: '4 failed', panel: 'failures' },
      { key: 'alert:7', label: 'Pool 7', reason: '3 agents offline', panel: 'agents' },
    ]);
  });

  it.each([
    ['waitP95', 'wait'],
    ['idleAgents', 'agents'],
    ['agentsOffline', 'agents'],
    ['failedRuns', 'failures'],
    ['collector', null],
    ['platform', null],
    ['productionDeploymentFailed', null],
  ])('marks the panel an open %s alert is about: %s', (condition, panel) => {
    const [problem] = problemsOf([], [{ ...alert(1), condition }]);

    expect(problem?.panel).toBe(panel);
  });
});

describe('which key figure a problem marks', () => {
  const problem = (panel: Problem['panel']): Problem => ({
    key: String(panel),
    label: '',
    reason: '',
    panel,
  });

  it('marks only the p95 wait for a long wait while no jobs are queued', () => {
    expect(figureAlerts([problem('wait')], 0)).toEqual({ queued: false, wait: true, failures: false });
  });

  it('marks jobs queued as well while jobs are waiting', () => {
    expect(figureAlerts([problem('wait')], 4)).toEqual({ queued: true, wait: true, failures: false });
  });

  it('marks jobs queued, not the wait, when a pool has no idle agent and jobs are waiting', () => {
    expect(figureAlerts([problem('agents')], 2)).toEqual({ queued: true, wait: false, failures: false });
    expect(figureAlerts([problem('agents')], 0)).toEqual({ queued: false, wait: false, failures: false });
  });

  it('marks only failed runs for failures', () => {
    expect(figureAlerts([problem('failures')], 5)).toEqual({ queued: false, wait: false, failures: true });
  });

  it('marks nothing for problems with no figure', () => {
    expect(figureAlerts([problem(null)], 5)).toEqual({ queued: false, wait: false, failures: false });
  });
});

describe('alert reasons', () => {
  it('drops the subject when the summary already starts with it', () => {
    expect(alertReason({ subject: 'Windows', summary: 'Windows: 1 of 120 agents offline' })).toBe(
      '1 of 120 agents offline',
    );
    expect(alertReason({ subject: 'Pool 7', summary: '3 agents offline' })).toBe('3 agents offline');
    const [problem] = problemsOf(
      [],
      [{ ...alert(5), subject: 'macOS', summary: 'macOS: 1 of 20 agents offline' }],
    );
    expect(problem).toMatchObject({ label: 'macOS', reason: '1 of 20 agents offline' });
  });
});

describe('attention over time', () => {
  it('rotates through several problems every 8 seconds', () => {
    const state = nextAttention(emptyAttention, [queue, idle], 0);

    expect(bannerAt(state, 0)).toEqual({ kind: 'problem', problem: queue, position: 1, of: 2 });
    expect(bannerAt(state, 7_999)).toMatchObject({ problem: queue });
    expect(bannerAt(state, 8_000)).toMatchObject({ problem: idle, position: 2 });
    expect(bannerAt(state, 16_000)).toMatchObject({ problem: queue, position: 1 });
  });

  it('shows a cleared problem as resolved for 60 seconds, then nothing', () => {
    const before = nextAttention(emptyAttention, [queue], 0);
    const after = nextAttention(before, [], 30_000);

    expect(bannerAt(after, 30_000)).toEqual({ kind: 'resolved', problem: queue });
    expect(bannerAt(after, 89_999)).toEqual({ kind: 'resolved', problem: queue });
    expect(bannerAt(after, 90_000)).toEqual({ kind: 'none' });
    expect(nextAttention(after, [], 90_000).resolved).toEqual([]);
  });

  it('starts the rotation from when the problems changed, so a new set shows its first problem first', () => {
    const state = nextAttention(nextAttention(emptyAttention, [queue], 5_000), [idle, queue], 13_000);

    expect(bannerAt(state, 13_000)).toMatchObject({ problem: idle, position: 1 });
    expect(bannerAt(state, 21_000)).toMatchObject({ problem: queue, position: 2 });
  });

  it('puts open problems before a resolved one, and a problem that comes back is no longer resolved', () => {
    const cleared = nextAttention(nextAttention(emptyAttention, [queue, idle], 0), [idle], 1_000);

    expect(bannerAt(cleared, 1_000)).toMatchObject({ kind: 'problem', problem: idle, of: 1 });
    const back = nextAttention(cleared, [idle, queue], 2_000);
    expect(back.resolved).toEqual([]);
  });

  it('keeps the same state when nothing changed', () => {
    const state = nextAttention(emptyAttention, [queue], 0);

    expect(nextAttention(state, [queue], 5_000)).toBe(state);
  });
});
