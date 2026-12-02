import { ListOrdered } from 'lucide-react';
import { useState } from 'react';
import { Link } from 'react-router';

import { PageHeader } from '@/app/page-header';
import { CollectionFilter, NotCollected, useCollectionFilter } from '@/components/collection-filter';
import { EmptyState } from '@/components/empty-state';
import { SortHeader } from '@/components/sort-header';
import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import { isAdmin, useCurrentUser } from '@/features/auth/current-user';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { usePools } from '@/features/ops/api';
import { ErrorPanel, Loading, StaleBanner } from '@/features/ops/board-states';
import { FreshnessNote } from '@/features/ops/freshness';
import { poolKey, usePoolChoice } from '@/features/ops/pool-choice';
import { PoolChips } from '@/features/ops/pool-chips';
import { sortRows, useTableSort } from '@/lib/table-sort';

import {
  useQueue,
  useQueueWaits,
  waitRanges,
  type PoolQueue,
  type QueueResponse,
  type WaitRange,
  type WaitsResponse,
} from './api';
import { formatWait } from './format';
import { WaitChart } from './wait-chart';
import { P50_NAME, P95_NAME, sliceLabel } from './wait-chart-options';

const title = 'Queue';
const summary = 'Jobs waiting for an agent.';

const rangeText: Record<WaitRange, string> = {
  '1h': 'hour',
  '6h': '6 hours',
  '24h': '24 hours',
  '7d': '7 days',
};

const sliceText: Record<number, string> = {
  300: '5 minutes',
  900: '15 minutes',
  3600: 'hour',
  21600: '6 hours',
};

/**
 * The queue board (F-031) for the connection chosen in the header: jobs queued and running per pool,
 * refreshed every 15 seconds, and how long jobs waited for an agent (p50 and p95) over a chosen range.
 */
export function QueuePage() {
  const user = useCurrentUser();
  const { connections, current } = useSelectedConnection();
  const collectionFilter = useCollectionFilter();
  const queue = useQueue(current?.id, collectionFilter.collection);

  return (
    <div className="mx-auto max-w-6xl">
      <PageHeader title={title} summary={summary} actions={<CollectionFilter filter={collectionFilter} />} />
      {render()}
    </div>
  );

  function render() {
    if (connections.isPending) {
      return <Loading label="Loading the queue" />;
    }
    if (connections.isError) {
      return (
        <ErrorPanel message="Connections could not be loaded." onRetry={() => void connections.refetch()} />
      );
    }
    if (current === undefined) {
      return (
        <EmptyState icon={ListOrdered} title="No Azure DevOps connection yet">
          {isAdmin(user.data) ? (
            <p>
              The queue appears here once a connection is added.{' '}
              <Link to="/settings" className="font-medium text-accent underline-offset-4 hover:underline">
                Add a connection in Settings
              </Link>
            </p>
          ) : (
            <p>Ask an administrator to add a connection to Azure DevOps.</p>
          )}
        </EmptyState>
      );
    }
    if (queue.isPending) {
      return <Loading label="Loading the queue" />;
    }
    if (queue.isError) {
      return <ErrorPanel message="The queue could not be loaded." onRetry={() => void queue.refetch()} />;
    }
    return <Board connectionId={current.id} data={queue.data} />;
  }
}

function Board({ connectionId, data }: { connectionId: string; data: QueueResponse }) {
  const neverCollected = data.freshness.every((freshness) => freshness.asOf === null);
  const several = data.freshness.length > 1;
  const { selected, pool, missing, choose } = usePoolChoice(data.pools);
  // Offline agents per pool, for the chips' warning marks; shared with the Agents page's query.
  const { collection } = useCollectionFilter();
  const agentPools = usePools(connectionId, collection || undefined);
  const offline = new Map(
    (agentPools.data?.pools ?? []).map((candidate) => [poolKey(candidate), candidate.offline]),
  );

  return (
    <div className="flex flex-col gap-6">
      <FreshnessNote freshness={data.freshness} />
      <StaleBanner freshness={data.freshness} />
      {data.pools.length === 0 ? (
        neverCollected ? (
          <NotCollected icon={ListOrdered}>
            <p>
              The collector reads this connection&apos;s queue every 30 seconds. It appears here after its
              first run.
            </p>
          </NotCollected>
        ) : (
          <EmptyState icon={ListOrdered} title="No agent pools">
            <p>This connection has no agent pools.</p>
          </EmptyState>
        )
      ) : (
        <>
          <PoolChips
            pools={data.pools.map((candidate) => {
              const down = offline.get(poolKey(candidate)) ?? 0;
              return {
                collection: candidate.collection,
                poolId: candidate.poolId,
                poolName: candidate.poolName,
                count: candidate.queued,
                countLabel: `${String(candidate.queued)} queued`,
                warning: down > 0 ? `${String(down)} offline` : undefined,
              };
            })}
            allCount={data.pools.reduce((total, candidate) => total + candidate.queued, 0)}
            allCountLabel={`${String(data.pools.reduce((total, candidate) => total + candidate.queued, 0))} queued`}
            selected={selected}
            onSelect={choose}
          />
          {missing ? (
            <p role="status" className="text-sm text-muted-foreground">
              The pool in the link is no longer listed, so all pools are shown.
            </p>
          ) : null}
          <section aria-labelledby="queue-now" className="flex flex-col gap-3">
            <h2 id="queue-now" className="text-lg font-semibold">
              Now
            </h2>
            <ul className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
              {data.pools.map((pool) => (
                <li key={poolKey(pool)}>
                  <PoolCard pool={pool} showCollection={several} />
                </li>
              ))}
            </ul>
          </section>
          <Waits connectionId={connectionId} pool={pool} />
        </>
      )}
    </div>
  );
}

function PoolCard({ pool, showCollection }: { pool: PoolQueue; showCollection: boolean }) {
  return (
    <GlassCard className="h-full">
      <article className="flex flex-col gap-3 p-5">
        <div>
          <h3 className="font-semibold">{pool.poolName}</h3>
          {showCollection ? <p className="text-xs text-muted-foreground">{pool.collection}</p> : null}
        </div>
        <dl className="grid grid-cols-3 gap-2 text-sm">
          <div className="flex flex-col">
            <dt className="text-muted-foreground">Queued</dt>
            <dd className="text-2xl font-semibold tabular-nums">{pool.queued}</dd>
          </div>
          <div className="flex flex-col">
            <dt className="text-muted-foreground">Running</dt>
            <dd className="text-2xl font-semibold tabular-nums">{pool.running}</dd>
          </div>
          <div className="flex flex-col">
            <dt className="text-muted-foreground">Longest wait</dt>
            <dd className="pt-2 font-medium tabular-nums">
              {pool.longestWaitSeconds === null ? 'None waiting' : formatWait(pool.longestWaitSeconds)}
            </dd>
          </div>
        </dl>
      </article>
    </GlassCard>
  );
}

function Waits({ connectionId, pool }: { connectionId: string; pool: PoolQueue | undefined }) {
  const [range, setRange] = useState<WaitRange>('24h');
  const [asTable, setAsTable] = useState(false);
  const waits = useQueueWaits(connectionId, range, pool, useCollectionFilter().collection);

  return (
    <GlassCard>
      <section aria-labelledby="queue-waits" className="flex flex-col gap-4 p-6">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h2 id="queue-waits" className="text-lg font-semibold">
            {pool === undefined ? 'Wait time' : `Wait time: ${pool.poolName}`}
          </h2>
          <div className="flex flex-wrap items-center gap-3">
            <div role="group" aria-label="Range" className="flex gap-1">
              {waitRanges.map((candidate) => (
                <Button
                  key={candidate}
                  size="sm"
                  variant={candidate === range ? 'primary' : 'outline'}
                  aria-pressed={candidate === range}
                  onClick={() => {
                    setRange(candidate);
                  }}
                >
                  {candidate}
                </Button>
              ))}
            </div>
            <Button
              size="sm"
              variant="outline"
              onClick={() => {
                setAsTable(!asTable);
              }}
            >
              {asTable ? 'Show as chart' : 'Show as table'}
            </Button>
          </div>
        </div>
        {waits.isPending ? (
          <Loading label="Loading wait times" plain />
        ) : waits.isError ? (
          <ErrorPanel message="Wait times could not be loaded." onRetry={() => void waits.refetch()} plain />
        ) : waits.data.jobs === 0 ? (
          <p className="text-sm text-muted-foreground">{`No jobs got an agent in the last ${rangeText[waits.data.range]}.`}</p>
        ) : asTable ? (
          <WaitTable data={waits.data} />
        ) : (
          <WaitChart data={waits.data} label={chartLabel(waits.data, pool?.poolName)} />
        )}
      </section>
    </GlassCard>
  );
}

function chartLabel(data: WaitsResponse, poolName: string | undefined): string {
  const median = data.p50Seconds === null ? '–' : formatWait(data.p50Seconds);
  const p95 = data.p95Seconds === null ? '–' : formatWait(data.p95Seconds);
  return `Wait time for ${poolName ?? 'all pools'} over the last ${rangeText[data.range]}: ${String(data.jobs)} jobs, median ${median}, 95th percentile ${p95}`;
}

function WaitTable({ data }: { data: WaitsResponse }) {
  const { sort, toggle, ariaSort } = useTableSort('waits', ['time', 'jobs', 'p50', 'p95']);
  const slices = sortRows(data.slices, sort, (slice, column) =>
    column === 'jobs'
      ? slice.jobs
      : column === 'p50'
        ? slice.p50Seconds
        : column === 'p95'
          ? slice.p95Seconds
          : new Date(slice.start),
  );
  const header = (id: string, label: string, last = false) => (
    <SortHeader
      sorted={ariaSort(id)}
      onToggle={() => {
        toggle(id);
      }}
      align={id === 'time' ? 'left' : 'right'}
      className={last ? 'px-0' : 'px-0 pr-4'}
    >
      {label}
    </SortHeader>
  );
  return (
    <div className="max-h-96 overflow-auto">
      <table className="w-full text-sm">
        <caption className="sr-only">{`Wait time per ${sliceText[data.sliceSeconds] ?? `${String(data.sliceSeconds)} seconds`}`}</caption>
        <thead>
          <tr className="text-left text-muted-foreground">
            {header('time', 'Time')}
            {header('jobs', 'Jobs')}
            {header('p50', P50_NAME)}
            {header('p95', P95_NAME, true)}
          </tr>
        </thead>
        <tbody>
          {slices.map((slice) => (
            <tr key={slice.start} className="border-t border-border">
              <td className="py-2 pr-4">{sliceLabel(Date.parse(slice.start), data.sliceSeconds)}</td>
              <td className="py-2 pr-4 text-right tabular-nums">{slice.jobs}</td>
              <td className="py-2 pr-4 text-right tabular-nums">
                {slice.p50Seconds === null ? '–' : formatWait(slice.p50Seconds)}
              </td>
              <td className="py-2 text-right tabular-nums">
                {slice.p95Seconds === null ? '–' : formatWait(slice.p95Seconds)}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
