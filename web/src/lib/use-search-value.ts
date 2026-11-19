import { useLocation, useNavigate } from 'react-router';

/**
 * One value kept in the address (`?name=value`), so a reload or a shared link keeps it. Read and
 * written through the location rather than useSearchParams: that hook's bundle carries an external
 * polyfill address in an error message, which the air-gapped build check refuses.
 */
export function useSearchValue(
  name: string,
): [string, (value: string, others?: Record<string, string>) => void] {
  const location = useLocation();
  const navigate = useNavigate();
  const value = new URLSearchParams(location.search).get(name) ?? '';
  // Other values changed together go in the same navigation: two separate calls would each start from the
  // address as rendered, and the second would undo the first.
  const setValue = (next: string, others: Record<string, string> = {}) => {
    const params = new URLSearchParams(location.search);
    for (const [key, item] of Object.entries({ ...others, [name]: next })) {
      if (item === '') {
        params.delete(key);
      } else {
        params.set(key, item);
      }
    }
    const search = params.toString();
    void navigate(
      { pathname: location.pathname, search: search === '' ? '' : `?${search}`, hash: location.hash },
      { replace: true },
    );
  };
  return [value, setValue];
}
