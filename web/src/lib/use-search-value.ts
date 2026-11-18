import { useLocation, useNavigate } from 'react-router';

/**
 * One value kept in the address (`?name=value`), so a reload or a shared link keeps it. Read and
 * written through the location rather than useSearchParams: that hook's bundle carries an external
 * polyfill address in an error message, which the air-gapped build check refuses.
 */
export function useSearchValue(name: string): [string, (value: string) => void] {
  const location = useLocation();
  const navigate = useNavigate();
  const value = new URLSearchParams(location.search).get(name) ?? '';
  const setValue = (next: string) => {
    const params = new URLSearchParams(location.search);
    if (next === '') {
      params.delete(name);
    } else {
      params.set(name, next);
    }
    const search = params.toString();
    void navigate(
      { pathname: location.pathname, search: search === '' ? '' : `?${search}`, hash: location.hash },
      { replace: true },
    );
  };
  return [value, setValue];
}
