import { QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import axe from 'axe-core';
import { http, HttpResponse } from 'msw';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router';
import { describe, expect, it } from 'vitest';

import { SelectedConnectionProvider } from '@/features/connections/selected-connection';
import { server } from '@/test/msw';
import { testQueryClient } from '@/test/render-app';

import { CollectionFilter, collectionParam, useCollectionFilter } from './collection-filter';

const id = '11111111-1111-4111-8111-111111111111';

function Probe({ allowAll = true }: { allowAll?: boolean }) {
  const filter = useCollectionFilter();
  const location = useLocation();
  return (
    <div>
      <CollectionFilter filter={filter} allowAll={allowAll} />
      <span data-testid="chosen">{collectionParam(filter) ?? 'all'}</span>
      <span data-testid="address">{location.search}</span>
    </div>
  );
}

function renderFilter(path = '/agents', collections = ['DefaultCollection', 'Fabrikam'], allowAll = true) {
  server.use(http.get('*/api/connections', () => HttpResponse.json([{ id, name: 'Prod', collections }])));
  render(
    <QueryClientProvider client={testQueryClient()}>
      <MemoryRouter initialEntries={[path]}>
        <SelectedConnectionProvider>
          <Routes>
            <Route path="*" element={<Probe allowAll={allowAll} />} />
          </Routes>
        </SelectedConnectionProvider>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

const select = () => screen.findByRole('combobox', { name: 'Collection' });

describe('collection filter (F-077)', () => {
  it('starts on all collections and lists each of the connection’s collections', async () => {
    renderFilter();

    const box = await select();
    expect(box).toHaveDisplayValue('All collections');
    expect([...box.querySelectorAll('option')].map((option) => option.textContent)).toEqual([
      'All collections',
      'DefaultCollection',
      'Fabrikam',
    ]);
    expect(screen.getByTestId('chosen')).toHaveTextContent('all');
  });

  it('keeps the choice in this page’s address, and clears it for all collections', async () => {
    const user = userEvent.setup();
    renderFilter('/agents?view=pools');

    await user.selectOptions(await select(), 'Fabrikam');
    expect(screen.getByTestId('chosen')).toHaveTextContent('Fabrikam');
    expect(screen.getByTestId('address')).toHaveTextContent('?view=pools&collection=Fabrikam');

    await user.selectOptions(await select(), 'All collections');
    expect(screen.getByTestId('address')).toHaveTextContent('?view=pools');
    expect(screen.getByTestId('chosen')).toHaveTextContent('all');
  });

  it('reads a collection from the address, matching its name ignoring case', async () => {
    renderFilter('/agents?collection=fabrikam');

    expect(await select()).toHaveDisplayValue('Fabrikam');
    expect(screen.getByTestId('chosen')).toHaveTextContent('Fabrikam');
  });

  it('falls back to all collections for a name the connection does not have, and says so', async () => {
    renderFilter('/agents?collection=Contoso');

    expect(await screen.findByRole('status')).toHaveTextContent(
      'This connection has no collection named “Contoso”, so all collections are shown.',
    );
    expect(screen.getByTestId('chosen')).toHaveTextContent('all');
    expect(await select()).toHaveDisplayValue('All collections');
  });

  it('shows nothing to choose when the connection has one collection', async () => {
    renderFilter('/agents', ['DefaultCollection']);

    await screen.findByTestId('chosen');
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(screen.queryByRole('combobox', { name: 'Collection' })).toBeNull();
  });

  it('offers no "All collections" where a page needs exactly one, starting on the first', async () => {
    renderFilter('/access', ['DefaultCollection', 'Fabrikam'], false);

    const box = await select();
    expect(box).toHaveDisplayValue('DefaultCollection');
    expect([...box.querySelectorAll('option')].map((option) => option.textContent)).toEqual([
      'DefaultCollection',
      'Fabrikam',
    ]);
  });

  it('is usable from the keyboard and has no serious accessibility violations', async () => {
    const user = userEvent.setup();
    renderFilter('/agents?collection=Contoso');
    await select();

    await user.tab();
    expect(await select()).toHaveFocus();
    const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
    expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
  });
});
