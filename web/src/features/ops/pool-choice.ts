import { useSearchValue } from '@/lib/use-search-value';

/** A pool's key: "Collection/Id", unique across a connection's collections. */
export function poolKey(pool: { collection: string; poolId: number }): string {
  return `${pool.collection}/${String(pool.poolId)}`;
}

/**
 * The pool chosen on an Ops page (F-036), kept in the address as `?pool=Collection/Id` so a reload
 * or a shared link keeps it. No value means all pools. A pool that is no longer listed counts as all
 * pools, and `missing` says so.
 */
export function usePoolChoice<T extends { collection: string; poolId: number }>(pools: T[]) {
  const [wanted, choose] = useSearchValue('pool');
  const pool = pools.find((candidate) => poolKey(candidate) === wanted);
  return {
    selected: pool === undefined ? '' : wanted,
    pool,
    missing: wanted !== '' && pool === undefined,
    choose,
  };
}
