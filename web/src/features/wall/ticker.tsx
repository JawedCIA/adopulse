import { CircleX, TriangleAlert } from 'lucide-react';
import type { CSSProperties } from 'react';

import { durationSince } from '@/features/agents/format';
import type { AlertItem } from '@/features/alerts/api';
import type { FailedRun } from '@/features/failures/api';
import { cn } from '@/lib/utils';

import { alertReason } from './attention';
import { wallType } from './wall-layout';

export type TickerItem = { key: string; kind: 'alert' | 'failed'; text: string };

/** The ticker's items: open alerts first, then the 10 newest failed runs of the last 24 hours. */
export function tickerItems(alerts: AlertItem[], runs: FailedRun[], now: number): TickerItem[] {
  return [
    ...alerts
      .filter((alert) => alert.state === 'open')
      .map((alert) => ({
        key: `alert-${String(alert.id)}`,
        kind: 'alert' as const,
        text: `${alert.subject}: ${alertReason(alert)}`,
      })),
    ...runs.slice(0, 10).map((run) => ({
      key: `run-${run.collection}-${String(run.buildId)}`,
      kind: 'failed' as const,
      text: `${run.pipelineName} ${run.buildNumber} failed${run.failedTask === null ? '' : ` at ${run.failedTask}`} · ${run.project} · ${durationSince(run.finishTime, now)} ago`,
    })),
  ];
}

/**
 * A line along the bottom that scrolls through open alerts and recent failures; with reduced motion it stays still
 * and shows what fits.
 */
export function Ticker({ items }: { items: TickerItem[] }) {
  if (items.length === 0) {
    return (
      <p
        className="rounded-xl border border-glass-border bg-glass px-[calc(2*var(--wu))] py-[calc(0.8*var(--wu))] text-muted-foreground"
        style={{ fontSize: wallType.label }}
      >
        No failed runs in the last 24 hours and no open alerts.
      </p>
    );
  }
  const line = (copy: number) => (
    <ul
      aria-hidden={copy > 0 ? true : undefined}
      className="flex shrink-0 items-center gap-[calc(4*var(--wu))] pr-[calc(4*var(--wu))]"
    >
      {items.map((item) => (
        <li
          key={`${item.key}-${String(copy)}`}
          className={cn(
            'flex items-center gap-2 whitespace-nowrap',
            item.kind === 'alert' ? 'font-semibold text-warning' : 'text-foreground',
          )}
        >
          {item.kind === 'alert' ? (
            <TriangleAlert aria-hidden="true" className="size-[1em] shrink-0" />
          ) : (
            <CircleX aria-hidden="true" className="size-[1em] shrink-0 text-failure" />
          )}
          {item.text}
        </li>
      ))}
    </ul>
  );
  return (
    <section
      aria-label="Recent failures and open alerts"
      className="overflow-hidden rounded-xl border border-glass-border bg-glass py-[calc(0.8*var(--wu))]"
      style={{ fontSize: wallType.label }}
    >
      <div
        className="app-ticker flex w-max"
        data-testid="ticker-line"
        style={{ '--ticker-duration': `${String(Math.max(30, items.length * 8))}s` } as CSSProperties}
      >
        {line(0)}
        {line(1)}
      </div>
    </section>
  );
}
