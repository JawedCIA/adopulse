import { screen, within } from '@testing-library/react';
import { describe, expect, it } from 'vitest';

import { writeThemePreference } from '@/lib/preferences';
import { renderApp } from '@/test/render-app';

const expectedAreas: [string, string][] = [
  ['/', 'Overview'],
  ['/agents', 'Agents'],
  ['/queue', 'Queue'],
  ['/pipelines', 'Pipelines'],
  ['/failures', 'Failures'],
  ['/alerts', 'Alerts'],
  ['/work-items', 'Work items'],
  ['/attachments', 'Attachments'],
  ['/tests', 'Tests'],
  ['/pull-requests', 'Pull requests'],
  ['/trends', 'Trends'],
  ['/environments', 'Environments'],
  ['/tasks', 'Tasks'],
  ['/usage', 'Usage'],
  ['/platform', 'Platform'],
  ['/access', 'Access'],
  ['/settings', 'Settings'],
];

describe('app shell', () => {
  it('shows the AdoPulse logo for the light theme', () => {
    renderApp();

    expect(screen.getByRole('img', { name: 'AdoPulse' })).toHaveAttribute(
      'src',
      '/brand/adopulse-logo-light.svg',
    );
  });

  it('switches to the dark logo in the dark theme', () => {
    writeThemePreference('dark');

    renderApp();

    expect(screen.getByRole('img', { name: 'AdoPulse' })).toHaveAttribute(
      'src',
      '/brand/adopulse-logo-dark.svg',
    );
  });

  it('has a sidebar link for every planned area, in order', () => {
    renderApp();

    const nav = screen.getByRole('navigation', { name: 'Main' });
    const links = within(nav).getAllByRole('link');

    expect(links.map((link) => [link.getAttribute('href'), link.textContent])).toEqual(expectedAreas);
  });

  it('shows a disabled connection selector until connections exist', async () => {
    renderApp();

    // Since F-020 the selector loads from the API first; the default test API has no connections.
    await screen.findByDisplayValue('No connections configured');
    const selector = screen.getByRole('combobox', { name: 'Connection' });

    expect(selector).toBeDisabled();
    expect(selector).toHaveDisplayValue('No connections configured');
  });

  it.each(expectedAreas)('routes %s to the %s page with an empty state', (path, title) => {
    renderApp(path);

    expect(screen.getByRole('heading', { level: 1, name: title })).toBeInTheDocument();
    const emptyState = screen.getByRole('status');
    expect(emptyState).toHaveTextContent(/\w+/);
    expect(
      within(screen.getByRole('navigation', { name: 'Main' })).getByRole('link', { name: title }),
    ).toHaveAttribute('aria-current', 'page');
  });

  it('navigates when a sidebar link is clicked', async () => {
    const { user } = renderApp();

    await user.click(screen.getByRole('link', { name: 'Failures' }));

    expect(screen.getByRole('heading', { level: 1, name: 'Failures' })).toBeInTheDocument();
  });

  it('sets the document title from the page', async () => {
    const { user } = renderApp();

    await user.click(screen.getByRole('link', { name: 'Queue' }));

    expect(document.title).toBe('Queue · AdoPulse');
  });
});
