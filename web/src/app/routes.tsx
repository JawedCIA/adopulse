import type { RouteObject } from 'react-router';

import { AppLayout } from './app-layout';
import { AreaPage } from './area-page';
import { areas } from './areas';
import { NotFoundPage } from './not-found-page';
import { RootError } from './root-error';

export const areaRoutes: RouteObject[] = areas.map((area) =>
  area.path === '/'
    ? { index: true, element: <AreaPage area={area} /> }
    : { path: area.path.slice(1), element: <AreaPage area={area} /> },
);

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
