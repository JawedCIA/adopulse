import { screen, within } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';

import { areaRoutes, buildRoutes } from '@/app/routes';
import { renderApp } from '@/test/render-app';

// F-005 structure: the visual design lives in CSS, but these hooks prove each surface uses
// the shared design system rather than one-off styling.

function glassCardAround(element: HTMLElement): HTMLElement | null {
  return element.closest('[data-slot="glass-card"]');
}

describe('glass cards', () => {
  it('frame the empty state on every area page', () => {
    renderApp('/agents');

    expect(glassCardAround(screen.getByRole('status'))).not.toBeNull();
  });

  it('frame the not-found page', () => {
    renderApp('/no-such-page');

    expect(glassCardAround(screen.getByRole('status'))).not.toBeNull();
  });

  it('frame the page error state', () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    function BrokenPage(): never {
      throw new Error('broken');
    }
    renderApp('/broken', buildRoutes([...areaRoutes, { path: 'broken', element: <BrokenPage /> }]));

    expect(glassCardAround(screen.getByRole('alert'))).not.toBeNull();
  });

  it('show the area icon in a glowing ring', async () => {
    // Every area has its own page now (the last, Overview, in F-037); its empty state without a connection uses the
    // shared EmptyState.
    renderApp('/');

    const empty = (await screen.findByText('No Azure DevOps connection yet')).closest('[role="status"]');
    const ring = within(empty as HTMLElement).getByTestId('icon-ring');
    expect(ring.querySelector('svg')).toHaveAttribute('aria-hidden', 'true');
  });
});

describe('sidebar', () => {
  it('marks only the active item with the teal accent', () => {
    renderApp('/platform');

    const nav = screen.getByRole('navigation', { name: 'Main' });
    const active = within(nav).getByRole('link', { name: 'Platform' });
    const inactive = within(nav).getByRole('link', { name: 'Settings' });

    expect(active).toHaveAttribute('data-active', 'true');
    expect(active.className).toMatch(/border-accent/);
    expect(inactive).toHaveAttribute('data-active', 'false');
    expect(inactive.className).not.toMatch(/border-accent/);
  });

  it('is a translucent glass panel', () => {
    renderApp();

    const sidebar = screen.getByRole('navigation', { name: 'Main' }).closest('aside');
    expect(sidebar?.className).toMatch(/bg-sidebar/);
    expect(sidebar?.className).toMatch(/backdrop-blur/);
  });
});

describe('ambient light', () => {
  it('is decorative: hidden from assistive technology and never clickable', () => {
    const { container } = renderApp();

    const ambient = container.querySelector('[data-slot="ambient-light"]');
    expect(ambient).not.toBeNull();
    expect(ambient).toHaveAttribute('aria-hidden', 'true');
    expect(ambient?.getAttribute('class')).toMatch(/pointer-events-none/);
  });
});

describe('header controls', () => {
  it('use the glass styling', () => {
    renderApp();

    expect(screen.getByRole('combobox', { name: 'Connection' }).className).toMatch(/bg-glass/);
    expect(screen.getByRole('group', { name: 'Theme' }).className).toMatch(/bg-glass/);
  });
});
