import type { LucideIcon } from 'lucide-react';
import type { ReactNode } from 'react';

type EmptyStateProps = {
  icon: LucideIcon;
  title: string;
  children: ReactNode;
};

/** A calm placeholder for a view with nothing to show yet: what will appear, and why it is empty. */
export function EmptyState({ icon: Icon, title, children }: EmptyStateProps) {
  return (
    <div
      role="status"
      className="flex flex-col items-center rounded-xl border border-dashed border-border bg-surface px-6 py-16 text-center"
    >
      <span className="mb-4 flex size-12 items-center justify-center rounded-full bg-background text-accent">
        <Icon aria-hidden="true" className="size-6" />
      </span>
      <p className="text-base font-semibold">{title}</p>
      <div className="mt-2 max-w-md text-sm text-muted-foreground">{children}</div>
    </div>
  );
}
