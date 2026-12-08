import type { AlertItem } from '@/features/alerts/api';
import type { OverviewCheck } from '@/features/overview/api';

// The wall's attention banner (F-086): what needs someone now, rotating, and what was just resolved.

/**
 * The panel a problem turns red: the agents, the p95 wait figure, the failed runs figure, or none (the collector, the
 * platform, deployments). An Overview check and an alert rule about the same condition share its id.
 */
export type Panel = 'agents' | 'wait' | 'failures' | null;

export type Problem = { key: string; label: string; reason: string; panel: Panel };

const panelOf: Record<string, Panel> = {
  idleAgents: 'agents',
  agentsOffline: 'agents',
  waitP95: 'wait',
  failedRuns: 'failures',
};

/** The key figures an open problem marks (F-096): each only the figure it is about. */
export type FigureAlerts = { queued: boolean; wait: boolean; failures: boolean };

/**
 * A long wait marks the p95 wait; "Jobs queued" is marked only while jobs are waiting and the queue has a problem
 * (a long wait, or a pool without an idle agent), never at 0.
 */
export function figureAlerts(problems: Problem[], queued: number): FigureAlerts {
  const panels = new Set(problems.map((problem) => problem.panel));
  return {
    queued: queued > 0 && (panels.has('wait') || panels.has('agents')),
    wait: panels.has('wait'),
    failures: panels.has('failures'),
  };
}

/** Overview checks in warning, then open alerts (acknowledged ones are someone's already). */
export function problemsOf(checks: OverviewCheck[], alerts: AlertItem[]): Problem[] {
  return [
    ...checks
      .filter((check) => check.status === 'warning')
      .map((check) => ({
        key: `check:${check.id}`,
        label: check.label,
        reason: check.reason ?? check.value,
        panel: panelOf[check.id] ?? null,
      })),
    ...alerts
      .filter((alert) => alert.state === 'open')
      .map((alert) => ({
        key: `alert:${String(alert.id)}`,
        label: alert.subject,
        reason: alertReason(alert),
        panel: panelOf[alert.condition] ?? null,
      })),
  ];
}

/** An alert's summary without its subject when the summary already starts with it. */
export function alertReason(alert: { subject: string; summary: string }): string {
  const prefix = `${alert.subject}: `;
  return alert.summary.startsWith(prefix) ? alert.summary.slice(prefix.length) : alert.summary;
}

/** `since`: when the open problems last changed; the rotation starts from it, so a new problem shows first. */
export type AttentionState = { open: Problem[]; since: number; resolved: { problem: Problem; at: number }[] };

export const emptyAttention: AttentionState = { open: [], since: 0, resolved: [] };

/** How long a cleared problem stays on the banner as "Resolved". */
export const resolvedForMs = 60_000;

/** How long each of several problems stays on the banner before the next. */
export const rotateEveryMs = 8_000;

/** The state after the problems seen at `now`: those gone are resolved from now, and old resolved ones drop off. */
export function nextAttention(state: AttentionState, problems: Problem[], now: number): AttentionState {
  const keys = new Set(problems.map((problem) => problem.key));
  const cleared = state.open
    .filter((problem) => !keys.has(problem.key))
    .map((problem) => ({ problem, at: now }));
  const resolved = [
    ...state.resolved.filter((entry) => !keys.has(entry.problem.key) && now - entry.at < resolvedForMs),
    ...cleared,
  ];
  const same =
    cleared.length === 0 &&
    resolved.length === state.resolved.length &&
    problems.length === state.open.length &&
    problems.every((problem, index) => {
      const before = state.open[index];
      return before?.key === problem.key && before.reason === problem.reason;
    });
  if (same) {
    return state;
  }
  const openChanged =
    problems.length !== state.open.length ||
    problems.some((problem, index) => state.open[index]?.key !== problem.key);
  return { open: problems, since: openChanged ? now : state.since, resolved };
}

export type Banner =
  | { kind: 'problem'; problem: Problem; position: number; of: number }
  | { kind: 'resolved'; problem: Problem }
  | { kind: 'none' };

/** What the banner shows at `now`: open problems in turn, otherwise the latest one resolved in the last 60 s. */
export function bannerAt(state: AttentionState, now: number): Banner {
  if (state.open.length > 0) {
    const index = Math.floor(Math.max(0, now - state.since) / rotateEveryMs) % state.open.length;
    const problem = state.open[index] ?? state.open[0];
    if (problem !== undefined) {
      return { kind: 'problem', problem, position: index + 1, of: state.open.length };
    }
  }
  const latest = state.resolved.filter((entry) => now - entry.at < resolvedForMs).at(-1);
  return latest === undefined ? { kind: 'none' } : { kind: 'resolved', problem: latest.problem };
}
