import { useEffect, useRef, type RefObject } from 'react';
import { NavLink, Outlet, useLocation, useMatch } from 'react-router';

import { AmbientLight } from '@/components/ambient-light';
import { ConnectionSelector } from '@/components/connection-selector';
import { AlertBell } from '@/features/alerts/alert-bell';
import { ThemeToggle } from '@/components/theme-toggle';
import { UserMenu } from '@/features/auth/user-menu';
import { SelectedConnectionProvider } from '@/features/connections/selected-connection';
import { cn } from '@/lib/utils';

import { areas, type Area, type AreaGroup } from './areas';
import { PageErrorBoundary } from './page-error-boundary';
import { useTheme } from './theme-provider';

const groups: AreaGroup[] = ['Operations', 'Insights', 'Administration'];

export function AppLayout() {
  const { pathname } = useLocation();
  const mainRef = useRef<HTMLElement>(null);
  useFocusHeadingOnNavigation(pathname, mainRef);

  return (
    // The header's connection choice is shared with the page below it.
    <SelectedConnectionProvider>
      <div className="relative min-h-dvh bg-background text-foreground md:flex">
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
          <header className="flex h-16 items-center justify-end gap-3 border-b border-glass-border px-6 backdrop-blur-md lg:px-10">
            <ConnectionSelector />
            <AlertBell />
            <ThemeToggle />
            <UserMenu />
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

function Sidebar() {
  const { resolvedTheme } = useTheme();

  return (
    <aside className="relative z-10 border-b border-glass-border bg-sidebar backdrop-blur-xl md:sticky md:top-0 md:h-dvh md:w-64 md:shrink-0 md:overflow-y-auto md:border-r md:border-b-0">
      <div className="px-6 pt-6 pb-4">
        <img src={`/brand/adopulse-logo-${resolvedTheme}.svg`} alt="AdoPulse" width={176} height={43} />
      </div>
      <nav aria-label="Main" className="px-4 pb-8">
        {groups.map((group) => (
          <div key={group} className="mt-6 first:mt-2">
            <p
              id={`nav-${group}`}
              className="px-3 pb-2 text-[0.7rem] font-semibold tracking-[0.14em] text-muted-foreground uppercase"
            >
              {group}
            </p>
            <ul aria-labelledby={`nav-${group}`} className="flex flex-col gap-1">
              {areas
                .filter((area) => area.group === group)
                .map((area) => (
                  <li key={area.path}>
                    <SidebarLink area={area} />
                  </li>
                ))}
            </ul>
          </div>
        ))}
      </nav>
    </aside>
  );
}

/** One sidebar item. The active one gets a teal border, soft glow, and teal icon. */
function SidebarLink({ area: { path, title, icon: Icon } }: { area: Area }) {
  const isActive = useMatch({ path, end: path === '/' }) !== null;

  return (
    <NavLink
      to={path}
      end={path === '/'}
      data-active={isActive}
      className={cn(
        'flex items-center gap-3 rounded-xl border px-3 py-2.5 text-sm transition-[color,background-color,border-color,box-shadow] duration-(--app-duration-fast)',
        isActive
          ? 'border-accent/60 bg-nav-active font-semibold text-nav-active-foreground shadow-[0_0_22px_-6px_var(--app-glow)]'
          : 'border-transparent text-muted-foreground hover:bg-glass hover:text-foreground',
      )}
    >
      <Icon
        aria-hidden="true"
        className={cn('size-[1.125rem] shrink-0', isActive ? 'text-accent' : 'text-muted-foreground')}
      />
      {title}
    </NavLink>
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
