import { screen, within } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';

import { areaRoutes, buildRoutes } from '@/app/routes';
import { writeSidebarCollapsed } from '@/lib/preferences';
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

    // F-035's floating design rings the active item in the accent; nothing else gets it.
    expect(active).toHaveAttribute('data-active', 'true');
    expect(active.className).toMatch(/ring-accent/);
    expect(inactive).toHaveAttribute('data-active', 'false');
    expect(inactive.className).not.toMatch(/ring-accent/);
  });

  it('is a translucent, floating glass panel', () => {
    renderApp();

    // F-035: the panel floats inside the sidebar's frame, rounded and off the window's edges.
    const panel = screen.getByRole('navigation', { name: 'Main' }).parentElement;
    expect(panel?.className).toMatch(/bg-sidebar/);
    expect(panel?.className).toMatch(/backdrop-blur/);
    expect(panel?.className).toMatch(/rounded-/);
    expect(panel?.closest('aside')?.className).toMatch(/(^|\s)p-3(\s|$)/);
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

describe('layers', () => {
  // jsdom cannot paint, so these pin the structure that keeps panels in front; the look is checked by eye.
  it('lifts the header above the page, so its panels open in front of the cards', () => {
    renderApp();

    const header = screen.getByRole('combobox', { name: 'Connection' }).closest('header');
    expect(header).toHaveClass('relative', 'z-20');
  });

  it('opens the rail tooltips outside the blurred sidebar panel', async () => {
    writeSidebarCollapsed(true);
    const { user } = renderApp();

    await user.hover(
      within(screen.getByRole('navigation', { name: 'Main' })).getByRole('link', { name: 'Agents' }),
    );

    const tip = screen.getByRole('tooltip', { hidden: true });
    expect(tip.parentElement).toBe(document.body);
  });
});

describe('header controls', () => {
  it('use the glass styling', () => {
    renderApp();

    expect(screen.getByRole('combobox', { name: 'Connection' }).className).toMatch(/bg-glass/);
    expect(screen.getByRole('group', { name: 'Theme' }).className).toMatch(/bg-glass/);
  });
});
