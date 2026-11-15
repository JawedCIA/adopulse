import { screen, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import { readConnectionPreference, writeConnectionPreference } from '@/lib/preferences';
import { problem, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

const two = [
  { id: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa', name: 'Alpha' },
  { id: 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb', name: 'Beta' },
];

function selector() {
  return screen.getByRole('combobox', { name: 'Connection' });
}

describe('connection selector', () => {
  it('shows a loading state while connections load', () => {
    server.use(
      http.get('*/api/connections', async () => {
        await delay('infinite');
        return HttpResponse.json([]);
      }),
    );

    renderApp();

    expect(selector()).toBeDisabled();
    expect(selector()).toHaveDisplayValue('Loading connections…');
  });

  it('says no connections are configured and links Admins to Settings', async () => {
    renderApp();

    expect(await screen.findByDisplayValue('No connections configured')).toBeDisabled();
    expect(screen.getByRole('link', { name: 'Add a connection' })).toHaveAttribute('href', '/settings');
  });

  it('shows no Settings link to non-Admins', async () => {
    server.use(http.get('*/api/me', () => HttpResponse.json(viewerUser)));

    renderApp();

    await screen.findByDisplayValue('No connections configured');
    expect(screen.queryByRole('link', { name: 'Add a connection' })).not.toBeInTheDocument();
  });

  it('shows an error state when connections cannot load', async () => {
    server.use(
      http.get('*/api/connections', () => problem(500, 'An error occurred while processing your request.')),
    );

    renderApp();

    expect(await screen.findByDisplayValue('Connections unavailable')).toBeDisabled();
  });

  it('lists connections and remembers the choice', async () => {
    server.use(http.get('*/api/connections', () => HttpResponse.json(two)));
    const { user } = renderApp();

    await screen.findByRole('option', { name: 'Beta' });
    expect(selector()).toBeEnabled();
    expect(
      within(selector())
        .getAllByRole('option')
        .map((o) => o.textContent),
    ).toEqual(['Alpha', 'Beta']);
    expect(selector()).toHaveDisplayValue('Alpha');

    await user.selectOptions(selector(), 'Beta');

    expect(readConnectionPreference()).toBe('bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb');
  });

  it('restores the remembered connection on the next visit', async () => {
    server.use(http.get('*/api/connections', () => HttpResponse.json(two)));
    writeConnectionPreference('bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb');

    renderApp();

    await screen.findByRole('option', { name: 'Beta' });
    expect(selector()).toHaveDisplayValue('Beta');
  });

  it('falls back to the first connection when the remembered one is gone', async () => {
    server.use(http.get('*/api/connections', () => HttpResponse.json(two)));
    writeConnectionPreference('cccccccc-cccc-4ccc-8ccc-cccccccccccc');

    renderApp();

    await screen.findByRole('option', { name: 'Alpha' });
    expect(selector()).toHaveDisplayValue('Alpha');
  });

  it('is reachable with Tab and named, so the keyboard can change it', async () => {
    server.use(http.get('*/api/connections', () => HttpResponse.json(two)));
    const { user } = renderApp();
    await screen.findByRole('option', { name: 'Beta' });

    for (let presses = 0; presses < 30 && document.activeElement !== selector(); presses++) {
      await user.tab();
    }
    expect(selector()).toHaveFocus();
    expect(selector()).toHaveAccessibleName('Connection');

    // A native select: the browser supplies arrow-key and type-ahead changes once it has focus.
    await user.selectOptions(selector(), 'Beta');
    expect(selector()).toHaveDisplayValue('Beta');
  });

  it('has no serious or critical axe violations with connections listed', async () => {
    server.use(http.get('*/api/connections', () => HttpResponse.json(two)));
    renderApp();
    await screen.findByRole('option', { name: 'Beta' });

    const results = await axe.run(document.body, {
      resultTypes: ['violations'],
      // jsdom does not lay out or paint, so contrast is checked in contrast.test.ts instead.
      rules: { 'color-contrast': { enabled: false } },
    });

    expect(
      results.violations
        .filter((violation) => violation.impact === 'serious' || violation.impact === 'critical')
        .map((violation) => violation.id),
    ).toEqual([]);
  });
});
