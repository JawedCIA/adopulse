import type { ComponentProps } from 'react';

import { cn } from '@/lib/utils';

/**
 * The shared glass surface for cards, panels, and states (F-005): translucent fill, thin border,
 * one corner radius, teal edge highlights, and a gentle hover lift. Styles live in theme.css.
 */
export function GlassCard({ className, ...props }: ComponentProps<'div'>) {
  return <div data-slot="glass-card" className={cn('glass-card', className)} {...props} />;
}
