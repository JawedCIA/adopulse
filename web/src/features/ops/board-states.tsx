import type { LucideIcon } from 'lucide-react';
import type { ReactNode } from 'react';

import { EmptyState } from '@/components/empty-state';
import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import { durationSince } from '@/features/agents/format';

import { collectionLabel } from '@/features/collector/api';

import type { CollectionFreshness } from './api';

// States shared by the Ops boards (agents, F-030; queue, F-031).

/** Warns, above a board, when a collection's data is old because the collector is late or failing. */
export function StaleBanner({ freshness }: { freshness: CollectionFreshness[] }) {
  const stale = freshness.filter(
    (entry) => entry.collectorState === 'late' || entry.collectorState === 'failing',
  );
  if (stale.length === 0) {
    return null;
  }
  const several = freshness.length > 1;
  return (
    <div role="status" className="flex flex-col gap-1 rounded-lg border border-warning/50 px-4 py-3 text-sm">
      {stale.map((entry) => (
        <p key={entry.collection ?? ''}>
          {several ? `${collectionLabel(entry.collection)}: ` : ''}
          {entry.asOf === null ? 'No data yet.' : `Data as of ${durationSince(entry.asOf)} ago.`}{' '}
          {`Collection is ${entry.collectorState}.`}
        </p>
      ))}
    </div>
  );
}

export function Loading({ label, plain = false }: { label: string; plain?: boolean }) {
  const bars = (
    <div role="status" aria-label={label} aria-busy="true" className="flex flex-col gap-3 p-6">
      <span className="sr-only">{`${label}…`}</span>
      <div className="h-5 w-40 animate-pulse rounded bg-glass-border" />
      <div className="h-4 w-64 animate-pulse rounded bg-glass-border" />
    </div>
  );
  return plain ? bars : <GlassCard>{bars}</GlassCard>;
}

export function ErrorPanel({
  message,
  onRetry,
  plain = false,
}: {
  message: string;
  onRetry: () => void;
  plain?: boolean;
}) {
  const panel = (
    <div role="alert" className="flex flex-col items-start gap-4 p-6">
      <p className="text-sm">{message} Check that the AdoPulse API is running, then try again.</p>
      <Button variant="outline" onClick={onRetry}>
        Try again
      </Button>
    </div>
  );
  return plain ? panel : <GlassCard>{panel}</GlassCard>;
}

/**
 * Says why the Agents and Queue pages have no Collection filter (F-081): agent pools belong to the server, so
 * every collection of a connection sees the same pools.
 */
export function ServerPoolsNote() {
  return (
    <p className="text-sm text-muted-foreground">
      Agent pools belong to the server, so they are the same for every collection.
    </p>
  );
}

/**
 * The empty state before the first collection of server-wide data (F-081). Unlike the F-077 `NotCollected`, it never
 * names a collection from the address: pools are not per collection.
 */
export function NotCollectedYet({ icon, children }: { icon: LucideIcon; children: ReactNode }) {
  return (
    <EmptyState icon={icon} title="Not collected yet">
      {children}
    </EmptyState>
  );
}
