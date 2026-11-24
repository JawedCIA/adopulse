import { Clock, TriangleAlert } from 'lucide-react';

import { durationSince } from '@/features/agents/format';
import { useNow } from '@/lib/use-now';
import { cn } from '@/lib/utils';

import type { CollectionFreshness } from './api';

/** A collector problem that makes data old: the job is late, or its runs fail. */
export type FreshnessWarning = 'late' | 'failing';

/** The worst warning among some collector states: failing before late; none when all are fine. */
export function worstWarning(states: readonly string[]): FreshnessWarning | null {
  if (states.includes('failing')) {
    return 'failing';
  }
  return states.includes('late') ? 'late' : null;
}

/** The oldest "as of" time among collections, so a page never claims to be fresher than its stalest part. */
export function oldestAsOf(freshness: readonly CollectionFreshness[]): string | null {
  const times = freshness.flatMap((entry) => (entry.asOf === null ? [] : [entry.asOf]));
  if (times.length === 0) {
    return null;
  }
  return times.reduce((oldest, time) => (new Date(time) < new Date(oldest) ? time : oldest));
}

const warningText: Record<FreshnessWarning, string> = {
  late: 'collection is late',
  failing: 'collection is failing',
};

/**
 * "Updated 12 s ago", ticking each second without refetching (F-034). With a warning it turns to the warning
 * color with an icon and says why, so it never relies on color alone. It is not a live region: a screen reader
 * would otherwise hear it every second.
 */
export function UpdatedAgo({
  asOf,
  warning,
  suffix,
  className,
}: {
  asOf: string;
  warning: FreshnessWarning | null;
  suffix?: string | undefined;
  className?: string;
}) {
  const now = useNow(1000);
  const Icon = warning === null ? Clock : TriangleAlert;
  return (
    <span
      data-freshness={warning ?? 'ok'}
      className={cn(
        'inline-flex items-center gap-1.5 text-xs',
        warning === null ? 'text-muted-foreground' : 'font-medium text-warning',
        className,
      )}
    >
      <Icon aria-hidden="true" className="size-3.5 shrink-0" />
      <span>
        Updated <time dateTime={asOf}>{durationSince(asOf, now)}</time> ago
        {suffix === undefined ? '' : ` ${suffix}`}
        {warning === null ? '' : ` · ${warningText[warning]}`}
      </span>
    </span>
  );
}

/**
 * A page's freshness line, from the collections its data came from: the oldest "as of" time, warning when any
 * collection's collector is late or failing. Nothing before the first collection, which the page shows itself.
 */
export function FreshnessNote({ freshness }: { freshness: readonly CollectionFreshness[] }) {
  const asOf = oldestAsOf(freshness);
  if (asOf === null) {
    return null;
  }
  const several = freshness.filter((entry) => entry.asOf !== null).length;
  return (
    <UpdatedAgo
      asOf={asOf}
      warning={worstWarning(freshness.map((entry) => entry.collectorState))}
      suffix={several > 1 ? `(oldest of ${String(several)} collections)` : undefined}
      className="self-start"
    />
  );
}
