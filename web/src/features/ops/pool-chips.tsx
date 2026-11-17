import { TriangleAlert } from 'lucide-react';
import { useRef, type KeyboardEvent } from 'react';

import { cn } from '@/lib/utils';

import { poolKey } from './pool-choice';

export type ChipPool = {
  collection: string;
  poolId: number;
  poolName: string;
  /** The number on the chip, with what it counts for screen readers: "6 agents", "2 queued". */
  count: number;
  countLabel: string;
  /** A problem worth a mark on the chip, for example "1 offline"; shown with an icon and text. */
  warning?: string | undefined;
};

type PoolChipsProps = {
  pools: ChipPool[];
  /** "All" chip's count and label. */
  allCount: number;
  allCountLabel: string;
  /** The chosen pool's key, or "" for all pools. */
  selected: string;
  onSelect: (key: string) => void;
};

/**
 * Pool choice as a row of chips (F-036): "All" and one chip per pool sorted by name, grouped by
 * collection when there are several. A single-choice group: arrow keys, Home, and End move the
 * choice, and only the chosen chip is in the tab order.
 */
export function PoolChips({ pools, allCount, allCountLabel, selected, onSelect }: PoolChipsProps) {
  const refs = useRef(new Map<string, HTMLButtonElement>());
  const collections = [...new Set(pools.map((pool) => pool.collection))].sort((a, b) => a.localeCompare(b));
  const grouped = collections.length > 1;
  const sorted = collections.flatMap((collection) =>
    pools
      .filter((pool) => pool.collection === collection)
      .sort((a, b) => a.poolName.localeCompare(b.poolName, undefined, { sensitivity: 'base' })),
  );
  const order = ['', ...sorted.map(poolKey)];

  function onKeyDown(event: KeyboardEvent) {
    const index = order.indexOf(selected);
    const next =
      event.key === 'ArrowRight' || event.key === 'ArrowDown'
        ? (index + 1) % order.length
        : event.key === 'ArrowLeft' || event.key === 'ArrowUp'
          ? (index - 1 + order.length) % order.length
          : event.key === 'Home'
            ? 0
            : event.key === 'End'
              ? order.length - 1
              : undefined;
    if (next === undefined) {
      return;
    }
    event.preventDefault();
    const key = order[next] ?? '';
    onSelect(key);
    refs.current.get(key)?.focus();
  }

  const chip = (key: string, name: string, count: number, countLabel: string, warning?: string) => {
    const checked = key === selected;
    return (
      <button
        key={key}
        ref={(element) => {
          if (element === null) {
            refs.current.delete(key);
          } else {
            refs.current.set(key, element);
          }
        }}
        type="button"
        role="radio"
        aria-checked={checked}
        aria-label={[name, countLabel, warning].filter(Boolean).join(', ')}
        tabIndex={checked ? 0 : -1}
        onKeyDown={onKeyDown}
        onClick={() => {
          onSelect(key);
        }}
        className={cn(
          'inline-flex items-center gap-2 rounded-full border px-3 py-1.5 text-sm transition-colors focus-visible:outline-2 focus-visible:outline-offset-2',
          checked
            ? 'border-accent bg-accent/15 font-semibold text-foreground'
            : 'border-glass-border bg-glass text-foreground hover:border-accent/60',
        )}
      >
        <span>{name}</span>
        <span className="rounded-full bg-glass-border px-1.5 text-xs tabular-nums">{count}</span>
        {warning === undefined ? null : (
          <span className="inline-flex items-center gap-1 text-xs text-warning">
            <TriangleAlert aria-hidden="true" className="size-3.5" />
            {warning}
          </span>
        )}
      </button>
    );
  };

  const all = chip('', 'All', allCount, allCountLabel);
  const chipsOf = (collection: string) =>
    sorted
      .filter((pool) => pool.collection === collection)
      .map((pool) => chip(poolKey(pool), pool.poolName, pool.count, pool.countLabel, pool.warning));

  return (
    <div role="radiogroup" aria-label="Pool" className="flex flex-col gap-2">
      {grouped ? (
        <>
          <div className="flex flex-wrap gap-2">{all}</div>
          {collections.map((collection) => (
            <div
              key={collection}
              role="group"
              aria-label={collection}
              className="flex flex-wrap items-center gap-2"
            >
              <span className="text-xs font-medium text-muted-foreground">{collection}</span>
              {chipsOf(collection)}
            </div>
          ))}
        </>
      ) : (
        <div className="flex flex-wrap gap-2">
          {all}
          {collections.flatMap(chipsOf)}
        </div>
      )}
    </div>
  );
}
