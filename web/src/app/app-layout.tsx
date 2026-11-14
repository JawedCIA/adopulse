import { useEffect, useRef, type RefObject } from 'react';
import { NavLink, Outlet, useLocation } from 'react-router';

import { ConnectionSelector } from '@/components/connection-selector';
import { ThemeToggle } from '@/components/theme-toggle';
import { cn } from '@/lib/utils';

import { areas, type AreaGroup } from './areas';
import { PageErrorBoundary } from './page-error-boundary';
import { useTheme } from './theme-provider';

const groups: AreaGroup[] = ['Operations', 'Insights', 'Administration'];

export function AppLayout() {
  const { pathname } = useLocation();
  const mainRef = useRef<HTMLElement>(null);
  useFocusHeadingOnNavigation(pathname, mainRef);

  return (
    <div className="min-h-dvh bg-background text-foreground md:flex">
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
      <div className="flex min-w-0 flex-1 flex-col">
        <header className="flex h-16 items-center justify-end gap-4 border-b border-border px-6">
          <ConnectionSelector />
          <ThemeToggle />
        </header>
        <main id="main" ref={mainRef} tabIndex={-1} className="flex-1 px-6 py-8 focus-visible:outline-hidden">
          <PageErrorBoundary key={pathname}>
            <Outlet />
          </PageErrorBoundary>
        </main>
      </div>
    </div>
  );
}

function Sidebar() {
  const { resolvedTheme } = useTheme();

  return (
    <aside className="border-b border-border bg-surface md:sticky md:top-0 md:h-dvh md:w-64 md:shrink-0 md:overflow-y-auto md:border-r md:border-b-0">
      <div className="px-5 py-5">
        <img src={`/brand/adopulse-logo-${resolvedTheme}.svg`} alt="AdoPulse" width={164} height={40} />
      </div>
      <nav aria-label="Main" className="px-3 pb-6">
        {groups.map((group) => (
          <div key={group} className="mt-4 first:mt-0">
            <p
              id={`nav-${group}`}
              className="px-2 pb-1 text-xs font-medium tracking-wide text-muted-foreground uppercase"
            >
              {group}
            </p>
            <ul aria-labelledby={`nav-${group}`} className="flex flex-col gap-0.5">
              {areas
                .filter((area) => area.group === group)
                .map(({ path, title, icon: Icon }) => (
                  <li key={path}>
                    <NavLink
                      to={path}
                      end={path === '/'}
                      className={({ isActive }) =>
                        cn(
                          'flex items-center gap-3 rounded-md px-2 py-2 text-sm transition-colors',
                          isActive
                            ? 'bg-nav-active font-medium text-nav-active-foreground'
                            : 'text-muted-foreground hover:bg-background hover:text-foreground',
                        )
                      }
                    >
                      <Icon aria-hidden="true" className="size-4 shrink-0" />
                      {title}
                    </NavLink>
                  </li>
                ))}
            </ul>
          </div>
        ))}
      </nav>
    </aside>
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
