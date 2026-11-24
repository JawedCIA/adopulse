import { Bell } from 'lucide-react';
import { Link } from 'react-router';

import { useSelectedConnection } from '@/features/connections/selected-connection';

import { useAlerts } from './api';

/** The header's alert bell (F-061): the open alerts of the chosen connection, linking to the Alerts page. */
export function AlertBell() {
  const { current } = useSelectedConnection();
  const alerts = useAlerts(current?.id, 'open');
  if (current === undefined) {
    return null;
  }
  const open = alerts.data?.open ?? 0;
  const label = open === 0 ? 'Alerts: none open' : `Alerts: ${String(open)} open`;
  return (
    <Link
      to="/alerts"
      aria-label={label}
      title={label}
      className="relative inline-flex size-9 items-center justify-center rounded-md text-muted-foreground hover:bg-glass hover:text-foreground"
    >
      <Bell aria-hidden="true" className={open > 0 ? 'size-5 text-warning' : 'size-5'} />
      {open > 0 ? (
        <span className="absolute -top-0.5 -right-0.5 flex size-4">
          <span className="absolute inline-flex size-full rounded-full bg-warning opacity-60 motion-safe:animate-ping" />
          <span className="relative inline-flex size-4 items-center justify-center rounded-full bg-warning text-[10px] font-semibold text-on-accent">
            {open > 9 ? '9+' : open}
          </span>
        </span>
      ) : null}
    </Link>
  );
}
