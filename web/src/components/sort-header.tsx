import { ArrowDown, ArrowUp, ArrowUpDown } from 'lucide-react';
import type { ReactNode } from 'react';

import { cn } from '@/lib/utils';

/**
 * A sortable column heading (F-080): a button that sorts ascending, then descending, then back to the table's own
 * order, with the direction as an icon and as aria-sort for screen readers. A faint two-way arrow marks a column
 * that can sort but is not sorted.
 */
export function SortHeader({
  children,
  sorted,
  onToggle,
  align = 'left',
  className,
}: {
  children: ReactNode;
  sorted: 'ascending' | 'descending' | 'none';
  onToggle: () => void;
  align?: 'left' | 'right';
  className?: string;
}) {
  const Icon = sorted === 'ascending' ? ArrowUp : sorted === 'descending' ? ArrowDown : ArrowUpDown;
  return (
    <th
      scope="col"
      aria-sort={sorted}
      className={cn(
        'px-3 py-2 font-medium text-muted-foreground',
        align === 'right' && 'text-right',
        className,
      )}
    >
      <button
        type="button"
        onClick={onToggle}
        className={cn(
          'inline-flex items-center gap-1 rounded hover:text-foreground',
          align === 'right' && 'flex-row-reverse',
          sorted !== 'none' && 'text-foreground',
        )}
      >
        {children}
        <Icon aria-hidden="true" className={cn('size-3.5 shrink-0', sorted === 'none' && 'opacity-40')} />
      </button>
    </th>
  );
}
