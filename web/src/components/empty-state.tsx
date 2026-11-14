import type { LucideIcon } from 'lucide-react';
import type { ReactNode } from 'react';

import { GlassCard } from '@/components/ui/glass-card';

type EmptyStateProps = {
  icon: LucideIcon;
  title: string;
  children: ReactNode;
};

/** A calm, finished-looking view for "nothing to show yet": what will appear, and why it is empty. */
export function EmptyState({ icon: Icon, title, children }: EmptyStateProps) {
  return (
    <GlassCard>
      <div role="status" className="flex flex-col items-center px-6 py-14 text-center sm:py-16">
        <span
          data-testid="icon-ring"
          className="mb-6 flex size-[4.5rem] items-center justify-center rounded-full border border-accent/50 bg-background/50 text-accent shadow-[0_0_28px_-4px_var(--app-glow)]"
        >
          <Icon aria-hidden="true" className="size-8" strokeWidth={1.75} />
        </span>
        <p className="text-xl font-semibold tracking-tight">{title}</p>
        <div className="mt-2 max-w-lg text-base text-muted-foreground">{children}</div>
      </div>
    </GlassCard>
  );
}
