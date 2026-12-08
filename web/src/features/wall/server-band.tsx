import { CircleCheck, CircleHelp, CircleX, Server, TriangleAlert } from 'lucide-react';

import { formatMs, formatShare, type PlatformHealth } from '@/features/platform/api';
import { cn } from '@/lib/utils';

import type { ServerStatus } from './server-status';
import { wallType } from './wall-layout';

const icon = { healthy: CircleCheck, degraded: TriangleAlert, down: CircleX, unknown: CircleHelp };
const tone = {
  healthy: 'border-success/50 bg-success/10 text-success',
  degraded: 'border-warning/60 bg-warning/10 text-warning',
  down: 'border-failure bg-failure/15 text-failure motion-safe:animate-pulse',
  unknown: 'border-glass-border bg-glass text-muted-foreground',
};

/**
 * The Azure DevOps server's own health (F-086), the wall's first panel: healthy, degraded, down, or unknown when the
 * wall's data is old, with how many collections answer and how fast the server answers (p95, last hour).
 */
export function ServerBand({
  status,
  platform,
  collections,
  collectionsAnswering,
}: {
  status: ServerStatus;
  platform: PlatformHealth | undefined;
  collections: number;
  collectionsAnswering: number;
}) {
  const Icon = icon[status.tone];
  return (
    <section
      aria-labelledby="wall-server"
      data-tone={status.tone}
      className={cn(
        'flex flex-wrap items-center justify-between gap-x-[calc(3*var(--wu))] gap-y-[calc(1*var(--wu))] rounded-2xl border-2 px-[calc(2.5*var(--wu))] py-[calc(0.8*var(--wu))]',
        tone[status.tone],
      )}
    >
      <div className="flex min-w-0 items-center gap-[calc(2*var(--wu))]">
        <Icon aria-hidden="true" className="size-[calc(4.5*var(--wu))] shrink-0" />
        <div className="min-w-0">
          <h2
            id="wall-server"
            className="flex items-center gap-2 text-muted-foreground"
            style={{ fontSize: wallType.small }}
          >
            <Server aria-hidden="true" className="size-[1em]" />
            Azure DevOps server
          </h2>
          {/* The status and when the server was last heard from on one line, to leave the height to the panels. */}
          <p className="flex flex-wrap items-baseline gap-x-[calc(2*var(--wu))]">
            <span className="font-bold leading-tight" style={{ fontSize: wallType.figure }}>
              {status.label}
            </span>
            <span className="text-foreground" style={{ fontSize: wallType.label }}>
              {status.detail}
            </span>
          </p>
        </div>
      </div>
      <dl className="flex flex-wrap gap-[calc(3*var(--wu))] text-foreground">
        <Fact
          label="Collections answering"
          value={`${String(collectionsAnswering)} of ${String(collections)}`}
          warn={collectionsAnswering < collections}
        />
        <Fact label="Response time, p95" value={formatMs(platform?.overall.p95Ms ?? null)} />
        <Fact label="Availability, 1 h" value={formatShare(platform?.availability ?? null)} />
      </dl>
    </section>
  );
}

function Fact({ label, value, warn = false }: { label: string; value: string; warn?: boolean }) {
  return (
    <div className="flex flex-col">
      <dt className="text-muted-foreground" style={{ fontSize: wallType.small }}>
        {label}
      </dt>
      <dd
        className={cn('font-bold leading-tight tabular-nums', warn && 'text-warning')}
        style={{ fontSize: wallType.figure }}
      >
        {value}
      </dd>
    </div>
  );
}
