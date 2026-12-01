import { QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import { problem, server } from '@/test/msw';
import { testQueryClient } from '@/test/render-app';

import { InventorySettings } from './inventory-settings';

const version = '11111111-1111-4111-8111-111111111111';

function renderSettings() {
  render(
    <QueryClientProvider client={testQueryClient()}>
      <InventorySettings />
    </QueryClientProvider>,
  );
}

const field = () =>
  screen.findByRole('spinbutton', { name: 'Commits in 6 months that make a project active' });

describe('inventory settings (F-076)', () => {
  it('shows the threshold and saves a new one with the loaded version', async () => {
    const sent: unknown[] = [];
    server.use(
      http.get('*/api/admin/inventory/settings', () =>
        HttpResponse.json({ activeCommitThreshold: 5, version }),
      ),
      http.put('*/api/admin/inventory/settings', async ({ request }) => {
        const body = await request.json();
        sent.push(body);
        return HttpResponse.json({
          activeCommitThreshold: 12,
          version: '22222222-2222-4222-8222-222222222222',
        });
      }),
    );
    const user = userEvent.setup();
    renderSettings();

    const input = await field();
    expect(input).toHaveValue(5);
    await user.clear(input);
    await user.type(input, '12');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByRole('status')).toHaveTextContent('Saved.');
    expect(sent).toEqual([{ version, activeCommitThreshold: 12 }]);
  });

  it('says when another administrator saved first', async () => {
    server.use(
      http.get('*/api/admin/inventory/settings', () =>
        HttpResponse.json({ activeCommitThreshold: 5, version }),
      ),
      http.put('*/api/admin/inventory/settings', () => problem(409, 'Changed by someone else')),
    );
    const user = userEvent.setup();
    renderSettings();

    await field();
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Another administrator changed this setting');
  });

  it('shows the server’s field error on the field', async () => {
    server.use(
      http.get('*/api/admin/inventory/settings', () =>
        HttpResponse.json({ activeCommitThreshold: 5, version }),
      ),
      http.put('*/api/admin/inventory/settings', () =>
        HttpResponse.json(
          {
            title: 'One or more validation errors occurred.',
            status: 400,
            errors: { activeCommitThreshold: ['Use a whole number from 1 to 1000.'] },
          },
          { status: 400, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    );
    const user = userEvent.setup();
    renderSettings();

    await field();
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Use a whole number from 1 to 1000.');
    expect(await field()).toHaveAttribute('aria-invalid', 'true');
  });

  it('shows loading, then an error with a way to try again', async () => {
    server.use(
      http.get('*/api/admin/inventory/settings', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    renderSettings();
    expect(await screen.findByRole('status')).toHaveTextContent('Loading the inventory settings');

    server.use(http.get('*/api/admin/inventory/settings', () => problem(500, 'Server error')));
    render(
      <QueryClientProvider client={testQueryClient()}>
        <InventorySettings />
      </QueryClientProvider>,
    );
    expect(await screen.findByRole('alert', {}, { timeout: 4000 })).toHaveTextContent('could not be loaded');
  });

  it('has no serious accessibility violations', async () => {
    renderSettings();
    await field();

    const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
    expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
  });
});
