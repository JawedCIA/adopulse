import { ChevronDown } from 'lucide-react';
import { useId } from 'react';

/**
 * Chooses the Azure DevOps connection the dashboard shows. Connection profiles arrive in F-020;
 * until then there is nothing to choose, so the control is disabled and says so.
 */
export function ConnectionSelector() {
  const id = useId();

  return (
    <div className="flex items-center gap-3">
      <label htmlFor={id} className="hidden text-sm text-muted-foreground sm:block">
        Connection
      </label>
      <div className="relative">
        <select
          id={id}
          disabled
          aria-label="Connection"
          className="h-10 appearance-none rounded-lg border border-control-border bg-glass pr-10 pl-4 text-sm text-foreground backdrop-blur-md transition-colors duration-(--app-duration-fast) disabled:cursor-not-allowed"
        >
          <option>No connections configured</option>
        </select>
        <ChevronDown
          aria-hidden="true"
          className="pointer-events-none absolute top-1/2 right-3 size-4 -translate-y-1/2 text-muted-foreground"
        />
      </div>
    </div>
  );
}
