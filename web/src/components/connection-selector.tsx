import { ChevronDown } from 'lucide-react';
import { useId } from 'react';
import { Link } from 'react-router';

import { isAdmin, useCurrentUser } from '@/features/auth/current-user';
import { useSelectedConnection } from '@/features/connections/selected-connection';

const selectClass =
  'h-10 appearance-none rounded-lg border border-control-border bg-glass pr-10 pl-4 text-sm text-foreground backdrop-blur-md transition-colors duration-(--app-duration-fast) disabled:cursor-not-allowed';

/**
 * Chooses the Azure DevOps connection the dashboard shows. The list and the choice are shared with
 * the pages through SelectedConnectionProvider, which remembers the choice through preferences.ts. While loading, on error, or with nothing configured,
 * the control is disabled and says why; Admins get a link to add a connection.
 */
export function ConnectionSelector() {
  const id = useId();
  const user = useCurrentUser();
  const { connections, current: selected, select } = useSelectedConnection();

  const list = connections.data ?? [];
  const status = connections.isPending
    ? 'Loading connections…'
    : connections.isError
      ? 'Connections unavailable'
      : list.length === 0
        ? 'No connections configured'
        : null;
  const current = selected?.id ?? '';

  return (
    <div className="flex items-center gap-3">
      <label htmlFor={id} className="hidden text-sm text-muted-foreground sm:block">
        Connection
      </label>
      <div className="relative">
        {status === null ? (
          <select
            id={id}
            aria-label="Connection"
            className={selectClass}
            value={current}
            onChange={(event) => {
              select(event.target.value);
            }}
          >
            {list.map((connection) => (
              <option key={connection.id} value={connection.id}>
                {connection.name}
              </option>
            ))}
          </select>
        ) : (
          <select id={id} aria-label="Connection" className={selectClass} disabled value={status}>
            <option value={status}>{status}</option>
          </select>
        )}
        <ChevronDown
          aria-hidden="true"
          className="pointer-events-none absolute top-1/2 right-3 size-4 -translate-y-1/2 text-muted-foreground"
        />
      </div>
      {status === 'No connections configured' && isAdmin(user.data) ? (
        <Link
          to="/settings"
          className="hidden text-sm font-medium text-accent underline-offset-4 hover:underline md:inline"
        >
          Add a connection
        </Link>
      ) : null}
    </div>
  );
}
