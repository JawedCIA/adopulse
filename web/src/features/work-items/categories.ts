import {
  Ban,
  CircleCheck,
  CircleDashed,
  CircleDot,
  CircleHelp,
  LoaderCircle,
  type LucideIcon,
} from 'lucide-react';

/**
 * How a state category looks (F-040): its label, icon (live states move, under motion-safe), the CSS
 * custom property for its chart color, and its swatch class. Known categories come in workflow order; any
 * other category the server sends shows under its own name, in the neutral color.
 */
export type CategoryLook = {
  label: string;
  icon: LucideIcon;
  motion?: string;
  token: string;
  fallback: string;
  swatch: string;
};

const known: Record<string, CategoryLook> = {
  Proposed: {
    label: 'Proposed',
    icon: CircleDashed,
    token: '--app-cat-proposed',
    fallback: '#4c58d9',
    swatch: 'bg-(--app-cat-proposed)',
  },
  InProgress: {
    label: 'In progress',
    icon: LoaderCircle,
    motion: 'motion-safe:animate-spin',
    token: '--app-cat-inprogress',
    fallback: '#cc4d8c',
    swatch: 'bg-(--app-cat-inprogress)',
  },
  Resolved: {
    label: 'Resolved',
    icon: CircleDot,
    token: '--app-cat-resolved',
    fallback: '#b87700',
    swatch: 'bg-(--app-cat-resolved)',
  },
  Completed: {
    label: 'Completed',
    icon: CircleCheck,
    token: '--app-cat-completed',
    fallback: '#00573f',
    swatch: 'bg-(--app-cat-completed)',
  },
  Removed: {
    label: 'Removed',
    icon: Ban,
    token: '--app-chart-neutral',
    fallback: '#858399',
    swatch: 'bg-(--app-chart-neutral)',
  },
};

/** The known categories in workflow order. */
export const knownCategories = ['Proposed', 'InProgress', 'Resolved', 'Completed', 'Removed'] as const;

export function categoryLook(category: string): CategoryLook {
  return (
    known[category] ?? {
      label: category === 'Unknown' ? 'No category' : category,
      icon: CircleHelp,
      token: '--app-chart-neutral',
      fallback: '#858399',
      swatch: 'bg-(--app-chart-neutral)',
    }
  );
}
