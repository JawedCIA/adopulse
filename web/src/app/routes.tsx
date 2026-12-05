import type { ReactNode } from 'react';
import type { RouteObject } from 'react-router';

import { AgentsPage } from '@/features/agents/agents-page';
import { AlertsPage } from '@/features/alerts/alerts-page';
import { AttachmentsPage } from '@/features/attachments/attachments-page';
import { AuthGate } from '@/features/auth/auth-gate';
import { FailuresPage } from '@/features/failures/failures-page';
import { PipelinesPage } from '@/features/pipelines/pipelines-page';
import { PullRequestsPage } from '@/features/pull-requests/pull-requests-page';
import { QueuePage } from '@/features/queue/queue-page';
import { TestsPage } from '@/features/tests/tests-page';
import { WorkItemsPage } from '@/features/work-items/work-items-page';
import { SettingsPage } from '@/features/settings/settings-page';
import { PlatformPage } from '@/features/platform/platform-page';
import { UsagePage } from '@/features/usage/usage-page';
import { AccessPage } from '@/features/access/access-page';
import { EnvironmentsPage } from '@/features/environments/environments-page';
import { OverviewPage } from '@/features/overview/overview-page';
import { TrendsPage } from '@/features/trends/trends-page';
import { TasksPage } from '@/features/tasks/tasks-page';
import { WallPage } from '@/features/wall/wall-page';
import { SelectedConnectionProvider } from '@/features/connections/selected-connection';

import { AppLayout } from './app-layout';
import { AreaPage } from './area-page';
import { areas } from './areas';
import { NotFoundPage } from './not-found-page';
import { RootError } from './root-error';

// Areas whose feature has been built get their real page; the rest show the empty area page.
const builtPages: Record<string, ReactNode> = {
  '/': <OverviewPage />,
  '/agents': <AgentsPage />,
  '/queue': <QueuePage />,
  '/pipelines': <PipelinesPage />,
  '/failures': <FailuresPage />,
  '/alerts': <AlertsPage />,
  '/work-items': <WorkItemsPage />,
  '/attachments': <AttachmentsPage />,
  '/platform': <PlatformPage />,
  '/usage': <UsagePage />,
  '/access': <AccessPage />,
  '/trends': <TrendsPage />,
  '/environments': <EnvironmentsPage />,
  '/tasks': <TasksPage />,
  '/tests': <TestsPage />,
  '/pull-requests': <PullRequestsPage />,
  '/settings': <SettingsPage />,
};

export const areaRoutes: RouteObject[] = areas.map((area) => {
  const element = builtPages[area.path] ?? <AreaPage area={area} />;
  return area.path === '/' ? { index: true, element } : { path: area.path.slice(1), element };
});

/** The app's route tree: the shell layout around the given pages, a not-found page, and the wall (F-086), full screen. */
export function buildRoutes(pages: RouteObject[]): RouteObject[] {
  return [
    {
      path: '/wall',
      element: (
        <AuthGate>
          <SelectedConnectionProvider>
            <WallPage />
          </SelectedConnectionProvider>
        </AuthGate>
      ),
      errorElement: <RootError />,
    },
    {
      path: '/',
      element: (
        <AuthGate>
          <AppLayout />
        </AuthGate>
      ),
      errorElement: <RootError />,
      children: [...pages, { path: '*', element: <NotFoundPage /> }],
    },
  ];
}

export const routes = buildRoutes(areaRoutes);
