import { TriangleAlert } from 'lucide-react';
import type { ReactNode } from 'react';

import type { OverviewResponse, TimelinePoint } from '@/features/overview/api';
import { formatWait } from '@/features/queue/format';
import { formatRate } from '@/features/trends/api';
import { cn } from '@/lib/utils';

import type { FigureAlerts } from './attention';
import { wallType } from './wall-layout';

/**
 * The wall's key figures (F-086), each with a 60-minute sparkline from the Overview timeline where it has the data:
 * the success rate (24 h) as a ring, jobs queued, p95 wait, and failed runs in the last hour.
 */
export function KeyFigures({
  overview,
  points,
  alerted = { queued: false, wait: false, failures: false },
}: {
  overview: OverviewResponse;
  points: TimelinePoint[];
  alerted?: FigureAlerts;
}) {
  const rate = overview.results.successRate24h;
  const successPerMinute = points.map((point) => {
    const finished = (point.succeeded ?? 0) + (point.failed ?? 0);
    return point.succeeded === null || finished === 0 ? null : point.succeeded / finished;
  });
  return (
    <section aria-labelledby="wall-figures" className="grid min-h-0 grid-cols-2 gap-[calc(1.5*var(--wu))]">
      <h2 id="wall-figures" className="sr-only">
        Key figures
      </h2>
      <Figure
        label="Success rate, 24 h"
        value={formatRate(rate)}
        spark={successPerMinute}
        tone={rateTone(rate)}
      >
        <Ring rate={rate} />
      </Figure>
      <Figure
        label="Jobs queued"
        value={String(overview.queue.queued)}
        spark={points.map((point) => point.queued)}
        tone={overview.queue.queued > 0 ? 'warning' : 'neutral'}
        alert={alerted.queued}
      />
      <Figure
        label="p95 wait, last hour"
        value={overview.queue.p95WaitSeconds === null ? '–' : formatWait(overview.queue.p95WaitSeconds)}
        spark={points.map((point) => point.p95WaitSeconds)}
        tone={(overview.queue.p95WaitSeconds ?? 0) > 300 ? 'problem' : 'neutral'}
        alert={alerted.wait}
      />
      <Figure
        label="Failed runs, last hour"
        value={String(overview.results.failedLastHour)}
        spark={points.map((point) => point.failed)}
        tone={overview.results.failedLastHour > 0 ? 'problem' : 'good'}
        alert={alerted.failures}
      />
    </section>
  );
}

type Tone = 'good' | 'warning' | 'problem' | 'neutral';

const toneText: Record<Tone, string> = {
  good: 'text-success',
  warning: 'text-warning',
  problem: 'text-failure',
  neutral: 'text-foreground',
};

function rateTone(rate: number | null): Tone {
  if (rate === null) {
    return 'neutral';
  }
  return rate >= 0.9 ? 'good' : rate >= 0.75 ? 'warning' : 'problem';
}

function Figure({
  label,
  value,
  spark,
  tone,
  alert = false,
  children,
}: {
  label: string;
  value: string;
  spark: (number | null)[];
  tone: Tone;
  alert?: boolean;
  children?: ReactNode;
}) {
  return (
    <div
      role="group"
      aria-label={label}
      data-alert={alert ? 'true' : undefined}
      className={cn(
        'flex min-w-0 flex-col gap-[calc(0.5*var(--wu))] rounded-xl border bg-glass px-[calc(1.8*var(--wu))] py-[calc(0.9*var(--wu))]',
        alert ? 'border-2 border-failure' : 'border-glass-border',
      )}
    >
      <span
        className="flex items-center gap-1.5 truncate text-muted-foreground"
        style={{ fontSize: wallType.small }}
      >
        {alert && (
          <TriangleAlert
            aria-label="Needs attention"
            role="img"
            className="size-[1.2em] shrink-0 text-failure"
          />
        )}
        {label}
      </span>
      <div className="flex items-center gap-[calc(1.2*var(--wu))]">
        {children}
        <span
          className={cn('shrink-0 font-bold tabular-nums leading-tight', toneText[tone])}
          style={{ fontSize: wallType.figure }}
        >
          {value}
        </span>
        <Sparkline values={spark} className={toneText[tone]} />
      </div>
    </div>
  );
}

/** A line over the last hour; minutes without a value leave a gap. */
export function Sparkline({ values, className }: { values: (number | null)[]; className?: string }) {
  const known = values.filter((value): value is number => value !== null);
  if (known.length < 2) {
    return <span aria-hidden="true" className="h-[calc(3.5*var(--wu))] min-w-0 flex-1" />;
  }
  const max = Math.max(...known);
  const min = Math.min(...known);
  const span = max - min || 1;
  const step = 100 / Math.max(1, values.length - 1);
  const segments: string[][] = [[]];
  values.forEach((value, index) => {
    if (value === null) {
      if (segments.at(-1)?.length !== 0) {
        segments.push([]);
      }
      return;
    }
    segments.at(-1)?.push(`${(index * step).toFixed(1)},${(28 - ((value - min) / span) * 26).toFixed(1)}`);
  });
  return (
    <svg
      aria-hidden="true"
      data-testid="sparkline"
      viewBox="0 0 100 30"
      preserveAspectRatio="none"
      className={cn('h-[calc(3.5*var(--wu))] min-w-0 flex-1 opacity-80', className)}
    >
      {segments
        .filter((segment) => segment.length > 1)
        .map((segment) => (
          <polyline
            key={segment[0]}
            points={segment.join(' ')}
            fill="none"
            stroke="currentColor"
            strokeWidth="2"
            vectorEffect="non-scaling-stroke"
          />
        ))}
    </svg>
  );
}

function Ring({ rate }: { rate: number | null }) {
  const circumference = 2 * Math.PI * 16;
  const filled = rate === null ? 0 : Math.max(0, Math.min(1, rate)) * circumference;
  return (
    <svg aria-hidden="true" viewBox="0 0 40 40" className="size-[calc(4.5*var(--wu))] shrink-0 -rotate-90">
      <circle
        cx="20"
        cy="20"
        r="16"
        fill="none"
        stroke="currentColor"
        strokeWidth="5"
        className="text-glass-border"
      />
      <circle
        cx="20"
        cy="20"
        r="16"
        fill="none"
        stroke="currentColor"
        strokeWidth="5"
        strokeLinecap="round"
        strokeDasharray={`${filled.toFixed(2)} ${circumference.toFixed(2)}`}
        className={toneText[rateTone(rate)]}
      />
    </svg>
  );
}
