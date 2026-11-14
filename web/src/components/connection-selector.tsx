import { useId } from 'react';

/**
 * Chooses the Azure DevOps connection the dashboard shows. Connection profiles arrive in F-020;
 * until then there is nothing to choose, so the control is disabled and says so.
 */
export function ConnectionSelector() {
  const id = useId();

  return (
    <div className="flex items-center gap-2">
      <label htmlFor={id} className="text-sm text-muted-foreground">
        Connection
      </label>
      <select
        id={id}
        disabled
        className="h-9 rounded-md border border-control-border bg-background px-3 text-sm text-muted-foreground disabled:cursor-not-allowed"
      >
        <option>No connections configured</option>
      </select>
    </div>
  );
}
