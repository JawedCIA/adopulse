import { screen } from '@testing-library/react';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import { adminUser, problem, server } from '@/test/msw';
import { renderApp } from '@/test/render-app';

const notice = { name: 'Demo notice' } as const;

describe('demo band (F-075)', () => {
  it('says on every page that the data comes from a simulated server when the app runs as the demo', async () => {
    server.use(http.get('*/api/me', () => HttpResponse.json({ ...adminUser, demo: true })));

    renderApp('/agents');

    const band = await screen.findByRole('complementary', notice);
    expect(band).toHaveTextContent('Demo: the data comes from a simulated Azure DevOps Server');
  });

  it('tags the wall as demo data in a corner, without a band that would move its layout', async () => {
    server.use(http.get('*/api/me', () => HttpResponse.json({ ...adminUser, demo: true })));

    renderApp('/wall');

    expect(await screen.findByRole('complementary', notice)).toHaveTextContent('Demo data');
  });

  it('shows nothing outside the demo', async () => {
    renderApp('/agents');

    await screen.findByText('alice');
    expect(screen.queryByRole('complementary', notice)).not.toBeInTheDocument();
  });

  it('shows nothing while the signed-in user is loading', async () => {
    server.use(
      http.get('*/api/me', async () => {
        await delay('infinite');
        return HttpResponse.json({ ...adminUser, demo: true });
      }),
    );

    renderApp('/agents');

    await screen.findByRole('heading', { level: 1, name: /Agents/ });
    expect(screen.queryByRole('complementary', notice)).not.toBeInTheDocument();
  });

  it('shows nothing when the signed-in user cannot be read', async () => {
    server.use(http.get('*/api/me', () => problem(500, 'Something went wrong')));

    renderApp('/agents');

    await screen.findByRole('heading', { level: 1, name: /Agents/ });
    expect(screen.queryByRole('complementary', notice)).not.toBeInTheDocument();
  });
});
