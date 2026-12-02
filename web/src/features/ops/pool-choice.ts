import { useSearchValue } from '@/lib/use-search-value';

/** A pool's key: its id alone, since agent pools belong to the server, not a collection (F-081). */
export function poolKey(pool: { poolId: number }): string {
  return String(pool.poolId);
}

/**
 * The pool chosen on an Ops page (F-036), kept in the address as `?pool=<id>` so a reload or a shared link keeps
 * it. No value means all pools. A pool that is no longer listed (or a link from before F-081, which named the
 * collection too) counts as all pools, and `missing` says so.
 */
export function usePoolChoice<T extends { poolId: number }>(pools: T[]) {
  const [wanted, choose] = useSearchValue('pool');
  const pool = pools.find((candidate) => poolKey(candidate) === wanted);
  return {
    selected: pool === undefined ? '' : wanted,
    pool,
    missing: wanted !== '' && pool === undefined,
    choose,
  };
}
