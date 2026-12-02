import { useMemo } from 'react';
import { useLocation, useNavigate } from 'react-router';

/** A table's sort (F-080): one column and its direction; null is the table's own order. */
export type TableSort = { column: string; direction: 'asc' | 'desc' } | null;

/** A value a column sorts by: numbers and dates by value, text ignoring case, missing values last. */
export type SortValue = string | number | boolean | Date | null | undefined;

const collator = new Intl.Collator(undefined, { sensitivity: 'base', numeric: true });

/** Compares two values ascending: numbers and dates by value, text ignoring case with numbers in order ("agent-2" before "agent-10"), blanks last. */
export function compareValues(a: SortValue, b: SortValue): number {
  const missingA = a === null || a === undefined || a === '';
  const missingB = b === null || b === undefined || b === '';
  if (missingA || missingB) {
    return missingA === missingB ? 0 : missingA ? 1 : -1;
  }
  if (a instanceof Date && b instanceof Date) {
    return a.getTime() - b.getTime();
  }
  if (typeof a === 'number' && typeof b === 'number') {
    return a - b;
  }
  if (typeof a === 'boolean' && typeof b === 'boolean') {
    return Number(a) - Number(b);
  }
  return collator.compare(String(a), String(b));
}

/** Rows sorted by one column (a stable sort; blanks stay last in both directions), or as they are without a sort. */
export function sortRows<T>(
  rows: readonly T[],
  sort: TableSort,
  value: (row: T, column: string) => SortValue,
): T[] {
  if (sort === null) {
    return [...rows];
  }
  const sign = sort.direction === 'asc' ? 1 : -1;
  return rows
    .map((row, index) => ({ row, index, key: value(row, sort.column) }))
    .sort((a, b) => {
      const blankA = a.key === null || a.key === undefined || a.key === '';
      const blankB = b.key === null || b.key === undefined || b.key === '';
      if (blankA !== blankB) {
        return blankA ? 1 : -1;
      }
      return sign * compareValues(a.key, b.key) || a.index - b.index;
    })
    .map((entry) => entry.row);
}

/** Two sorts are the same column and direction. */
function sameSort(a: TableSort, b: TableSort): boolean {
  return a?.column === b?.column && a?.direction === b?.direction;
}

/**
 * TanStack Table's sorting function for a table's columns (F-080): compares cells like compareValues, and keeps blanks
 * last in both directions (TanStack reverses the comparison for a descending sort, so a blank's place is reversed too).
 */
export function cellSortingFn(desc: boolean) {
  const sign = desc ? -1 : 1;
  return (
    rowA: { getValue: (id: string) => unknown },
    rowB: { getValue: (id: string) => unknown },
    id: string,
  ) => {
    const a = rowA.getValue(id) as SortValue;
    const b = rowB.getValue(id) as SortValue;
    const blankA = a === null || a === undefined || a === '';
    const blankB = b === null || b === undefined || b === '';
    if (blankA !== blankB) {
      return sign * (blankA ? 1 : -1);
    }
    return compareValues(a, b);
  };
}

/**
 * A table's sort, kept in the address per table (`?sort.<table>=<column>:<asc|desc>`) so a sorted view can be shared
 * (F-080). Toggling a column goes ascending, descending, then back to the table's own order. A column the table does
 * not have falls back to its own order.
 *
 * A table whose own order is itself a sort (agents by name) passes it as `defaultSort`: it is the sort when the address
 * has none, toggling its column first turns it the other way, and a toggle that lands on it clears the address.
 */
export function useTableSort(table: string, columns: readonly string[], defaultSort: TableSort = null) {
  const location = useLocation();
  const navigate = useNavigate();
  const key = `sort.${table}`;
  const raw = new URLSearchParams(location.search).get(key) ?? '';
  const [column = '', direction = ''] = raw.split(':');
  const chosen: TableSort =
    columns.includes(column) && (direction === 'asc' || direction === 'desc') ? { column, direction } : null;
  const sort: TableSort = chosen ?? defaultSort;

  const set = (next: TableSort) => {
    const params = new URLSearchParams(location.search);
    if (next === null) {
      params.delete(key);
    } else {
      params.set(key, `${next.column}:${next.direction}`);
    }
    const search = params.toString();
    void navigate(
      { pathname: location.pathname, search: search === '' ? '' : `?${search}`, hash: location.hash },
      { replace: true },
    );
  };

  const toggle = (target: string) => {
    let next: TableSort;
    if (chosen === null && defaultSort?.column === target) {
      next = { column: target, direction: defaultSort.direction === 'asc' ? 'desc' : 'asc' };
    } else if (chosen?.column !== target) {
      next = { column: target, direction: 'asc' };
    } else if (chosen.direction === 'asc') {
      next = { column: target, direction: 'desc' };
    } else {
      next = null;
    }
    set(defaultSort !== null && sameSort(next, defaultSort) ? null : next);
  };

  const ariaSort = (target: string): 'ascending' | 'descending' | 'none' =>
    sort?.column === target ? (sort.direction === 'asc' ? 'ascending' : 'descending') : 'none';

  return { sort, toggle, ariaSort };
}

/**
 * useTableSort for a TanStack Table (F-080): also gives the table its `sorting` state and a `defaultColumn` whose
 * sortingFn compares like every other table. Both stay the same between renders for the same sort.
 */
export function useTableSorting(table: string, columns: readonly string[], defaultSort: TableSort = null) {
  const { sort, toggle, ariaSort } = useTableSort(table, columns, defaultSort);
  const column = sort?.column;
  const desc = sort?.direction === 'desc';
  const sorting = useMemo(() => (column === undefined ? [] : [{ id: column, desc }]), [column, desc]);
  const defaultColumn = useMemo(() => ({ sortingFn: cellSortingFn(desc) }), [desc]);
  return { sort, toggle, ariaSort, sorting, defaultColumn };
}
