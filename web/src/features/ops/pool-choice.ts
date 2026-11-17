import { useLocation, useNavigate } from 'react-router';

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
  // Read and written through the location rather than useSearchParams: that hook's bundle carries an
  // external polyfill address in an error message, which the air-gapped build check refuses.
  const location = useLocation();
  const navigate = useNavigate();
  const wanted = new URLSearchParams(location.search).get('pool') ?? '';
  const pool = pools.find((candidate) => poolKey(candidate) === wanted);
  const choose = (key: string) => {
    const next = new URLSearchParams(location.search);
    if (key === '') {
      next.delete('pool');
    } else {
      next.set('pool', key);
    }
    const search = next.toString();
    void navigate(
      { pathname: location.pathname, search: search === '' ? '' : `?${search}`, hash: location.hash },
      { replace: true },
    );
  };
  return {
    selected: pool === undefined ? '' : wanted,
    pool,
    missing: wanted !== '' && pool === undefined,
    choose,
  };
}
