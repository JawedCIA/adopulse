import { PanelLeftClose, PanelLeftOpen } from 'lucide-react';
import { useCallback, useEffect, useState } from 'react';
import { createPortal } from 'react-dom';
import { NavLink, useMatch } from 'react-router';

import { useAlerts } from '@/features/alerts/api';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { useOverview } from '@/features/overview/api';
import { readSidebarCollapsed, writeSidebarCollapsed } from '@/lib/preferences';
import { cn } from '@/lib/utils';

import { areas, type Area, type AreaGroup } from './areas';
import { useTheme } from './theme-provider';

/** The page groups at the top; Administration sits apart at the bottom. */
const topGroups: AreaGroup[] = ['Operations', 'Insights'];
const bottomGroup: AreaGroup = 'Administration';

/** Below this width the sidebar starts as the icon rail, unless the viewer chose otherwise. */
export const SMALL_SCREEN_PX = 768;

function startsCollapsed(): boolean {
  const stored = readSidebarCollapsed();
  if (stored !== null) {
    return stored;
  }
  return (
    typeof window.matchMedia === 'function' &&
    window.matchMedia(`(max-width: ${String(SMALL_SCREEN_PX - 1)}px)`).matches
  );
}

/** True while the keyboard is in a field, where Ctrl+B belongs to the field. */
function typingIn(target: EventTarget | null): boolean {
  return (
    target instanceof HTMLElement &&
    (target.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName))
  );
}

/**
 * The sidebar (F-035): a floating, rounded panel that follows the theme, with every area by group and
 * Administration at the bottom. It collapses to an icon rail with its button or Ctrl+B (Cmd+B on a Mac); the choice
 * is kept in this browser, and below 768 px the rail is the default. In the rail the active area is a bright bubble
 * with a tab on the panel's edge, each item keeps its name for screen readers and shows it in a dark tooltip on hover
 * and keyboard focus. Count badges come from queries the app already makes for the chosen connection.
 */
export function Sidebar() {
  const { resolvedTheme } = useTheme();
  const [collapsed, setCollapsed] = useState(startsCollapsed);
  const badges = useBadges();

  const toggle = useCallback(() => {
    setCollapsed((current) => {
      writeSidebarCollapsed(!current);
      return !current;
    });
  }, []);

  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      if (
        event.key.toLowerCase() === 'b' &&
        (event.ctrlKey || event.metaKey) &&
        !event.altKey &&
        !event.shiftKey &&
        !typingIn(event.target)
      ) {
        event.preventDefault();
        toggle();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => {
      window.removeEventListener('keydown', onKey);
    };
  }, [toggle]);

  const group = (name: AreaGroup) => (
    <div key={name} className={cn(collapsed ? 'flex flex-col items-center' : '')}>
      <p
        id={`nav-${name}`}
        className={cn(
          'px-4 pb-2 text-[0.68rem] font-semibold tracking-[0.14em] text-muted-foreground uppercase',
          collapsed && 'sr-only',
        )}
      >
        {name}
      </p>
      <ul
        aria-labelledby={`nav-${name}`}
        className={cn('flex flex-col', collapsed ? 'items-center gap-2' : 'gap-1')}
      >
        {areas
          .filter((area) => area.group === name)
          .map((area) => (
            <li key={area.path}>
              <SidebarLink area={area} collapsed={collapsed} badge={badges[area.path]} />
            </li>
          ))}
      </ul>
    </div>
  );

  return (
    // The outer frame keeps the panel off the window's edges; the panel floats inside it.
    <aside data-collapsed={collapsed} className="sticky top-0 z-10 flex h-dvh shrink-0 p-3">
      <div
        className={cn(
          'flex h-full flex-col rounded-[1.75rem] border border-glass-border bg-sidebar shadow-[0_18px_40px_-18px_rgba(10,5,64,0.45)] backdrop-blur-xl transition-[width] duration-(--app-duration-fast)',
          collapsed ? 'w-[4.25rem]' : 'w-64',
        )}
      >
        <div
          className={cn(
            'flex items-center pt-4 pb-3',
            collapsed ? 'flex-col gap-2 px-2' : 'justify-between gap-2 pr-3 pl-5',
          )}
        >
          {collapsed ? (
            <span className="inline-flex size-11 items-center justify-center rounded-full bg-surface/60 ring-1 ring-glass-border">
              <img src="/brand/favicon.svg" alt="AdoPulse" width={26} height={26} />
            </span>
          ) : (
            <img src={`/brand/adopulse-logo-${resolvedTheme}.svg`} alt="AdoPulse" width={156} height={38} />
          )}
          <button
            type="button"
            aria-expanded={!collapsed}
            aria-controls="main-nav"
            aria-label={collapsed ? 'Expand the sidebar' : 'Collapse the sidebar'}
            title={`${collapsed ? 'Expand' : 'Collapse'} the sidebar (Ctrl+B)`}
            onClick={toggle}
            className="inline-flex size-8 shrink-0 items-center justify-center rounded-full text-muted-foreground hover:bg-glass hover:text-foreground"
          >
            {collapsed ? (
              <PanelLeftOpen aria-hidden="true" className="size-4" />
            ) : (
              <PanelLeftClose aria-hidden="true" className="size-4" />
            )}
          </button>
        </div>
        <nav
          id="main-nav"
          aria-label="Main"
          className={cn(
            'flex min-h-0 flex-1 flex-col overflow-x-hidden overflow-y-auto pb-4',
            collapsed ? 'px-1.5' : 'px-3',
          )}
        >
          <div className={cn('flex flex-col', collapsed ? 'gap-4' : 'gap-5')}>{topGroups.map(group)}</div>
          <div className={cn('mt-auto pt-4', collapsed && 'border-t border-glass-border')}>
            {group(bottomGroup)}
          </div>
        </nav>
      </div>
    </aside>
  );
}

/** A count shown beside an area: the number, and the words that complete the link's name ("3 offline"). */
export type Badge = { count: number; words: string };

/** "99+" above 99. */
export function badgeText(count: number): string {
  return count > 99 ? '99+' : String(count);
}

/**
 * The badges of the chosen connection, from the Overview and the open alerts it already loads: offline agents,
 * queued jobs, failed runs in the last hour, and open alerts. A badge is left out at zero and while its data is
 * loading, failed, or not collected.
 */
export function useBadges(): Partial<Record<string, Badge>> {
  const { current } = useSelectedConnection();
  const overview = useOverview(current?.id);
  const alerts = useAlerts(current?.id, 'open');
  const badges: Partial<Record<string, Badge>> = {};
  const add = (path: string, count: number | undefined, words: string) => {
    if (count !== undefined && count > 0) {
      badges[path] = { count, words: `${String(count)} ${words}` };
    }
  };
  const data = overview.isSuccess ? overview.data : undefined;
  if (data !== undefined) {
    add('/agents', data.agents.status === 'ready' ? data.agents.offline : undefined, 'offline');
    add('/queue', data.queue.status === 'ready' ? data.queue.queued : undefined, 'queued');
    add(
      '/failures',
      data.results.status === 'ready' ? data.results.failedLastHour : undefined,
      'failed in the last hour',
    );
  }
  add('/alerts', alerts.isSuccess ? alerts.data.open : undefined, 'open');
  return badges;
}

/**
 * One item. In the rail: a round icon target; the active one is a bright bubble with a glow and a tab on the panel's
 * edge. Expanded: a pill with the name; the active one is a bright pill with bold text. Either way more than color
 * marks the active area (shape, tab, weight).
 */
function SidebarLink({
  area: { path, title, icon: Icon },
  collapsed,
  badge,
}: {
  area: Area;
  collapsed: boolean;
  badge: Badge | undefined;
}) {
  const isActive = useMatch({ path, end: path === '/' }) !== null;
  const name = badge === undefined ? title : `${title}, ${badge.words}`;
  const tip = useRailTooltip(collapsed);
  return (
    <>
      <NavLink
        to={path}
        end={path === '/'}
        aria-label={name}
        data-active={isActive}
        {...tip.handlers}
        className={cn(
          'relative flex items-center text-sm transition-[color,background-color,box-shadow] duration-(--app-duration-fast)',
          collapsed ? 'size-11 justify-center rounded-full' : 'gap-3 rounded-full px-4 py-2.5',
          isActive
            ? 'bg-surface font-semibold text-foreground shadow-[0_0_20px_-4px_var(--app-glow)] ring-1 ring-accent/40'
            : 'text-muted-foreground hover:bg-glass hover:text-foreground',
        )}
      >
        {isActive && collapsed ? (
          // The tab on the panel's edge beside the active bubble.
          <span
            aria-hidden="true"
            data-active-tab=""
            className="absolute top-1/2 -right-2.5 h-6 w-1.5 -translate-y-1/2 rounded-full bg-accent"
          />
        ) : null}
        <Icon
          aria-hidden="true"
          className={cn('size-[1.125rem] shrink-0', isActive ? 'text-accent' : 'text-muted-foreground')}
        />
        {collapsed ? null : <span className="min-w-0 flex-1 truncate">{title}</span>}
        {badge === undefined ? null : (
          <span
            aria-hidden="true"
            data-badge={badge.count}
            className={cn(
              'inline-flex min-w-5 items-center justify-center rounded-full bg-failure px-1.5 text-[10px] leading-5 font-semibold text-white tabular-nums ring-2 ring-[var(--app-sidebar-solid)]',
              collapsed && 'absolute -top-0.5 -right-0.5 min-w-4 px-1 leading-4',
            )}
          >
            {badgeText(badge.count)}
          </span>
        )}
      </NavLink>
      {/* At the end of the body: inside the blurred panel, position: fixed would be measured from the panel, not the
          window, and the scrolling nav could clip it. */}
      {tip.at === null
        ? null
        : createPortal(
            <span
              role="tooltip"
              aria-hidden="true"
              style={{ top: tip.at.top, left: tip.at.left }}
              className="pointer-events-none fixed z-50 -translate-y-1/2 rounded-lg bg-foreground px-2.5 py-1 text-xs font-medium whitespace-nowrap text-background shadow-lg"
            >
              {badge === undefined ? title : `${title} · ${badge.words}`}
            </span>,
            document.body,
          )}
    </>
  );
}

/**
 * The rail's tooltip: the item's name beside it on hover and on keyboard focus (Escape hides it), placed with fixed
 * positioning so the rail's scrolling never clips it. It repeats the link's accessible name, so it is hidden from
 * screen readers. Only in the rail.
 */
function useRailTooltip(enabled: boolean) {
  const [at, setAt] = useState<{ top: number; left: number } | null>(null);
  const show = (event: { currentTarget: Element }) => {
    if (enabled) {
      const rect = event.currentTarget.getBoundingClientRect();
      setAt({ top: rect.top + rect.height / 2, left: rect.right + 14 });
    }
  };
  const hide = () => {
    setAt(null);
  };
  return {
    at: enabled ? at : null,
    handlers: {
      onMouseEnter: show,
      onMouseLeave: hide,
      onFocus: show,
      onBlur: hide,
      onKeyDown: (event: React.KeyboardEvent) => {
        if (event.key === 'Escape') {
          hide();
        }
      },
    },
  };
}
