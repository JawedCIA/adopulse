import { Check } from 'lucide-react';

import { GlassCard } from '@/components/ui/glass-card';
import type { PoolSummary } from '@/features/ops/api';
import { cn } from '@/lib/utils';

export function poolKey(pool: Pick<PoolSummary, 'collection' | 'poolId'>): string {
  return `${pool.collection}/${String(pool.poolId)}`;
}

type PoolCardsProps = {
  pools: PoolSummary[];
  /** Collections in the order to show them; a heading per collection when there are several. */
  collections: string[];
  selected: string | undefined;
  onSelect: (key: string) => void;
};

/** One card per pool with its agent counts; choosing a card shows that pool's agents below. */
export function PoolCards({ pools, collections, selected, onSelect }: PoolCardsProps) {
  const grouped = collections.length > 1;
  return (
    <div className="flex flex-col gap-6">
      {collections.map((collection) => {
        const inCollection = pools.filter((pool) => pool.collection === collection);
        if (inCollection.length === 0) {
          return null;
        }
        return (
          <section
            key={collection}
            aria-label={grouped ? undefined : 'Pools'}
            className="flex flex-col gap-3"
          >
            {grouped ? <h2 className="text-lg font-semibold">{collection}</h2> : null}
            <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
              {inCollection.map((pool) => (
                <PoolCard
                  key={poolKey(pool)}
                  pool={pool}
                  selected={selected === poolKey(pool)}
                  onSelect={() => {
                    onSelect(poolKey(pool));
                  }}
                />
              ))}
            </div>
          </section>
        );
      })}
    </div>
  );
}

function PoolCard({
  pool,
  selected,
  onSelect,
}: {
  pool: PoolSummary;
  selected: boolean;
  onSelect: () => void;
}) {
  return (
    <GlassCard
      className={cn(
        'transition-[border-color,box-shadow,background-color]',
        selected && 'border-2 border-accent bg-accent/10 shadow-[0_0_28px_-6px_var(--app-glow)]',
      )}
    >
      <button
        type="button"
        aria-pressed={selected}
        onClick={onSelect}
        className="flex w-full flex-col gap-3 rounded-[inherit] p-5 text-left focus-visible:outline-2"
      >
        <span className="flex items-baseline justify-between gap-3">
          <span className="flex items-center gap-2 text-base font-semibold">
            {pool.poolName}
            {selected ? (
              <span className="inline-flex items-center gap-1 rounded-full bg-accent px-2 py-0.5 text-xs font-medium text-on-accent">
                <Check aria-hidden="true" className="size-3" />
                Selected
              </span>
            ) : null}
          </span>
          <span className="text-sm text-muted-foreground">{`${String(pool.total)} agents`}</span>
        </span>
        <span className="flex flex-wrap gap-x-4 gap-y-1 text-sm">
          <span className="text-success">{`${String(pool.online)} online`}</span>
          <span
            className={pool.offline > 0 ? 'text-failure' : 'text-muted-foreground'}
          >{`${String(pool.offline)} offline`}</span>
          <span>{`${String(pool.busy)} busy`}</span>
          <span>{`${String(pool.idle)} idle`}</span>
          <span className="text-muted-foreground">{`${String(pool.disabled)} disabled`}</span>
        </span>
        {pool.driftedAgents > 0 ? (
          <span className="text-sm text-warning">{`${String(pool.driftedAgents)} on another version`}</span>
        ) : null}
      </button>
    </GlassCard>
  );
}
