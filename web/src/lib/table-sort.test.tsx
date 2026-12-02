import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import axe from 'axe-core';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router';
import { describe, expect, it } from 'vitest';

import { SortHeader } from '@/components/sort-header';

import { cellSortingFn, compareValues, sortRows, useTableSort, type TableSort } from './table-sort';

type Row = { name: string; count: number | null; when: string };

const rows: Row[] = [
  { name: 'agent-10', count: 3, when: '2026-12-01T10:00:00Z' },
  { name: 'Agent-2', count: null, when: '2026-12-01T09:00:00Z' },
  { name: 'agent-1', count: 12, when: '2026-12-01T11:00:00Z' },
];

function Probe({ defaultSort = null }: { defaultSort?: TableSort }) {
  const { sort, toggle, ariaSort } = useTableSort('agents', ['name', 'count'], defaultSort);
  const location = useLocation();
  const sorted = sortRows(rows, sort, (row, column) => (column === 'count' ? row.count : row.name));
  return (
    <>
      <table>
        <caption>Agents</caption>
        <thead>
          <tr>
            <SortHeader
              sorted={ariaSort('name')}
              onToggle={() => {
                toggle('name');
              }}
            >
              Name
            </SortHeader>
            <SortHeader
              sorted={ariaSort('count')}
              onToggle={() => {
                toggle('count');
              }}
              align="right"
            >
              Count
            </SortHeader>
          </tr>
        </thead>
        <tbody>
          {sorted.map((row) => (
            <tr key={row.name}>
              <td>{row.name}</td>
              <td>{row.count ?? '–'}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <span data-testid="address">{location.search}</span>
    </>
  );
}

function renderProbe(path = '/agents', defaultSort: TableSort = null) {
  render(
    <MemoryRouter initialEntries={[path]}>
      <Routes>
        <Route path="*" element={<Probe defaultSort={defaultSort} />} />
      </Routes>
    </MemoryRouter>,
  );
}

const names = () =>
  screen
    .getAllByRole('row')
    .slice(1)
    .map((row) => row.firstElementChild?.textContent);

describe('table sort (F-080)', () => {
  it('compares numbers and dates by value, text ignoring case with numbers in order, and blanks last', () => {
    expect(compareValues(2, 10)).toBeLessThan(0);
    expect(compareValues(new Date('2026-01-02'), new Date('2026-01-10'))).toBeLessThan(0);
    expect(compareValues('agent-2', 'Agent-10')).toBeLessThan(0);
    expect(compareValues('abc', 'ABC')).toBe(0);
    expect(compareValues(null, 1)).toBeGreaterThan(0);
    expect(compareValues('', 'a')).toBeGreaterThan(0);
  });

  it('sorts ascending, then descending, then back to the table’s own order, kept in the address', async () => {
    const user = userEvent.setup();
    renderProbe();
    const heading = screen.getByRole('columnheader', { name: 'Name' });

    expect(names()).toEqual(['agent-10', 'Agent-2', 'agent-1']);
    expect(heading).toHaveAttribute('aria-sort', 'none');
    await user.click(screen.getByRole('button', { name: 'Name' }));
    expect(names()).toEqual(['agent-1', 'Agent-2', 'agent-10']);
    expect(heading).toHaveAttribute('aria-sort', 'ascending');
    expect(screen.getByTestId('address')).toHaveTextContent('?sort.agents=name%3Aasc');

    await user.click(screen.getByRole('button', { name: 'Name' }));
    expect(names()).toEqual(['agent-10', 'Agent-2', 'agent-1']);
    expect(heading).toHaveAttribute('aria-sort', 'descending');

    await user.click(screen.getByRole('button', { name: 'Name' }));
    expect(names()).toEqual(['agent-10', 'Agent-2', 'agent-1']);
    expect(heading).toHaveAttribute('aria-sort', 'none');
    expect(screen.getByTestId('address')).toBeEmptyDOMElement();
  });

  it('keeps blanks last in both directions, and works from the keyboard', async () => {
    const user = userEvent.setup();
    renderProbe();
    const button = screen.getByRole('button', { name: 'Count' });

    button.focus();
    await user.keyboard('{Enter}');
    expect(names()).toEqual(['agent-10', 'agent-1', 'Agent-2']);
    await user.keyboard(' ');
    expect(names()).toEqual(['agent-1', 'agent-10', 'Agent-2']);
  });

  it('reads a sort from the address, and falls back to the table’s own order for a column it does not have', () => {
    renderProbe('/agents?sort.agents=count:desc');
    expect(names()).toEqual(['agent-1', 'agent-10', 'Agent-2']);
  });

  it('ignores an unknown column or direction in the address', () => {
    renderProbe('/agents?sort.agents=version:asc');
    expect(names()).toEqual(['agent-10', 'Agent-2', 'agent-1']);
  });

  it('starts from a table’s own sort, turns its column the other way first, and clears the address on landing back', async () => {
    const user = userEvent.setup();
    renderProbe('/agents', { column: 'name', direction: 'asc' });
    const heading = screen.getByRole('columnheader', { name: 'Name' });

    expect(names()).toEqual(['agent-1', 'Agent-2', 'agent-10']);
    expect(heading).toHaveAttribute('aria-sort', 'ascending');
    await user.click(screen.getByRole('button', { name: 'Name' }));
    expect(names()).toEqual(['agent-10', 'Agent-2', 'agent-1']);
    expect(screen.getByTestId('address')).toHaveTextContent('?sort.agents=name%3Adesc');

    await user.click(screen.getByRole('button', { name: 'Name' }));
    expect(names()).toEqual(['agent-1', 'Agent-2', 'agent-10']);
    expect(heading).toHaveAttribute('aria-sort', 'ascending');
    expect(screen.getByTestId('address')).toBeEmptyDOMElement();

    await user.click(screen.getByRole('button', { name: 'Count' }));
    await user.click(screen.getByRole('button', { name: 'Count' }));
    expect(screen.getByTestId('address')).toHaveTextContent('?sort.agents=count%3Adesc');
    await user.click(screen.getByRole('button', { name: 'Count' }));
    expect(names()).toEqual(['agent-1', 'Agent-2', 'agent-10']);
    expect(screen.getByTestId('address')).toBeEmptyDOMElement();
  });

  it('gives TanStack Table the same comparison, with blanks last whichever way it sorts', () => {
    const row = (value: unknown) => ({ getValue: () => value });
    const ascending = cellSortingFn(false);
    const descending = cellSortingFn(true);

    expect(ascending(row('agent-2'), row('agent-10'), 'count')).toBeLessThan(0);
    expect(ascending(row(''), row(3), 'count')).toBeGreaterThan(0);
    // TanStack negates the result when descending, so a blank must compare "before" to end up last.
    expect(-descending(row(''), row(3), 'count')).toBeGreaterThan(0);
    expect(-descending(row(2), row(10), 'count')).toBeGreaterThan(0);
  });

  it('has no serious accessibility violations', async () => {
    renderProbe('/agents?sort.agents=name:asc');

    const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
    expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
  });
});
