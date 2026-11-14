import { Monitor, Moon, Sun, type LucideIcon } from 'lucide-react';

import { useTheme } from '@/app/theme-provider';
import type { ThemePreference } from '@/lib/preferences';

const options: { value: ThemePreference; label: string; icon: LucideIcon }[] = [
  { value: 'system', label: 'System', icon: Monitor },
  { value: 'light', label: 'Light', icon: Sun },
  { value: 'dark', label: 'Dark', icon: Moon },
];

/** System, Light, or Dark as a native radio group: arrow keys and screen readers work for free. */
export function ThemeToggle() {
  const { preference, setPreference } = useTheme();

  return (
    <fieldset className="flex gap-0.5 rounded-lg border border-control-border bg-glass p-1 backdrop-blur-md">
      <legend className="sr-only">Theme</legend>
      {options.map(({ value, label, icon: Icon }) => (
        <label key={value} className="relative cursor-pointer" title={label}>
          <input
            type="radio"
            name="theme"
            value={value}
            checked={preference === value}
            onChange={() => {
              setPreference(value);
            }}
            className="peer sr-only"
          />
          <span className="flex size-8 items-center justify-center rounded-md text-muted-foreground transition-colors duration-(--app-duration-fast) peer-checked:bg-nav-active peer-checked:text-accent peer-focus-visible:outline-2 peer-focus-visible:outline-offset-2 peer-focus-visible:outline-ring hover:text-foreground">
            <Icon aria-hidden="true" className="size-4" />
            <span className="sr-only">{label}</span>
          </span>
        </label>
      ))}
    </fieldset>
  );
}
