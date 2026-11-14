import { screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';

import { areaRoutes, buildRoutes } from '@/app/routes';
import { renderApp } from '@/test/render-app';

describe('error states', () => {
  it('shows a not-found page with a link home for unknown routes', async () => {
    const { user } = renderApp('/no-such-page');

    expect(screen.getByRole('heading', { level: 1, name: 'Page not found' })).toBeInTheDocument();
    expect(screen.getByRole('navigation', { name: 'Main' })).toBeInTheDocument();

    await user.click(screen.getByRole('link', { name: 'Go to Overview' }));

    expect(screen.getByRole('heading', { level: 1, name: 'Overview' })).toBeInTheDocument();
  });

  it('shows an error state with retry when a page throws, and recovers', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    let broken = true;
    function FlakyPage() {
      if (broken) {
        throw new Error('render failed');
      }
      return <h1>Recovered page</h1>;
    }
    const { user } = renderApp(
      '/flaky',
      buildRoutes([...areaRoutes, { path: 'flaky', element: <FlakyPage /> }]),
    );

    const alert = screen.getByRole('alert');
    expect(alert).toHaveTextContent('This page could not be displayed');
    expect(screen.getByRole('navigation', { name: 'Main' })).toBeInTheDocument();
    expect(alert).not.toHaveTextContent('render failed');

    broken = false;
    await user.click(screen.getByRole('button', { name: 'Try again' }));

    expect(screen.getByRole('heading', { level: 1, name: 'Recovered page' })).toBeInTheDocument();
  });

  it('clears the error state when navigating to another page', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    function BrokenPage(): never {
      throw new Error('always broken');
    }
    const { user } = renderApp(
      '/broken',
      buildRoutes([...areaRoutes, { path: 'broken', element: <BrokenPage /> }]),
    );
    expect(screen.getByRole('alert')).toBeInTheDocument();

    await user.click(screen.getByRole('link', { name: 'Agents' }));

    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(screen.getByRole('heading', { level: 1, name: 'Agents' })).toBeInTheDocument();
  });
});
