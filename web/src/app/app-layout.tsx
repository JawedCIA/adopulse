import { useEffect, useRef, type RefObject } from 'react';
import { Outlet, useLocation } from 'react-router';

import { AmbientLight } from '@/components/ambient-light';
import { ConnectionSelector } from '@/components/connection-selector';
import { DemoBand } from '@/components/demo-band';
import { AlertBell } from '@/features/alerts/alert-bell';
import { LiveStatus } from '@/features/live/live-status';
import { ThemeToggle } from '@/components/theme-toggle';
import { UserMenu } from '@/features/auth/user-menu';
import { SelectedConnectionProvider } from '@/features/connections/selected-connection';

import { PageErrorBoundary } from './page-error-boundary';
import { HeaderClock } from './header-clock';
import { Sidebar } from './sidebar';

export function AppLayout() {
  const { pathname } = useLocation();
  const mainRef = useRef<HTMLElement>(null);
  useFocusHeadingOnNavigation(pathname, mainRef);

  return (
    // The header's connection choice is shared with the page below it.
    <SelectedConnectionProvider>
      <div className="relative flex min-h-dvh bg-background text-foreground">
        <AmbientLight />
        <a
          href="#main"
          onClick={(event) => {
            // Move focus explicitly: browsers differ on focusing a fragment target.
            event.preventDefault();
            mainRef.current?.focus();
          }}
          className="sr-only rounded-md bg-surface px-4 py-2 text-sm font-medium focus:not-sr-only focus:fixed focus:top-3 focus:left-3 focus:z-50"
        >
          Skip to main content
        </a>
        <Sidebar />
        <div className="relative z-10 flex min-w-0 flex-1 flex-col">
          <DemoBand />
          <header className="relative z-20 flex h-16 items-center justify-between gap-3 border-b border-glass-border px-6 backdrop-blur-md lg:px-10">
            {/* The header is its own layer (its blur), so it sits above the page: its panels (the status details) open in
                front of the page's glass cards, not behind them. */}
            <HeaderClock />
            <div className="flex min-w-0 items-center gap-3">
              <LiveStatus />
              <ConnectionSelector />
              <AlertBell />
              <ThemeToggle />
              <UserMenu />
            </div>
          </header>
          <main
            id="main"
            ref={mainRef}
            tabIndex={-1}
            className="flex-1 px-6 py-10 focus-visible:outline-hidden lg:px-10"
          >
            <PageErrorBoundary key={pathname}>
              <Outlet />
            </PageErrorBoundary>
          </main>
        </div>
      </div>
    </SelectedConnectionProvider>
  );
}

/** After an in-app navigation, move focus to the new page's heading so screen readers announce it. */
function useFocusHeadingOnNavigation(pathname: string, mainRef: RefObject<HTMLElement | null>) {
  const previousPath = useRef(pathname);

  useEffect(() => {
    if (previousPath.current === pathname) {
      return;
    }
    previousPath.current = pathname;
    mainRef.current?.querySelector<HTMLElement>('h1')?.focus();
  }, [pathname, mainRef]);
}
