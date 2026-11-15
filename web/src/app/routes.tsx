import type { ReactNode } from 'react';
import type { RouteObject } from 'react-router';

import { SettingsPage } from '@/features/settings/settings-page';

import { AppLayout } from './app-layout';
import { AreaPage } from './area-page';
import { areas } from './areas';
import { NotFoundPage } from './not-found-page';
import { RootError } from './root-error';

// Areas whose feature has been built get their real page; the rest show the empty area page.
const builtPages: Record<string, ReactNode> = {
  '/settings': <SettingsPage />,
};

export const areaRoutes: RouteObject[] = areas.map((area) => {
  const element = builtPages[area.path] ?? <AreaPage area={area} />;
  return area.path === '/' ? { index: true, element } : { path: area.path.slice(1), element };
});

/** The app's route tree: the shell layout around the given pages, plus a not-found page. */
export function buildRoutes(pages: RouteObject[]): RouteObject[] {
  return [
    {
      path: '/',
      element: <AppLayout />,
      errorElement: <RootError />,
      children: [...pages, { path: '*', element: <NotFoundPage /> }],
    },
  ];
}

export const routes = buildRoutes(areaRoutes);
