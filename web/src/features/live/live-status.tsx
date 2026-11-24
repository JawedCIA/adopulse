import { LoaderCircle, Radio, TimerReset } from 'lucide-react';

import { useSelectedConnection } from '@/features/connections/selected-connection';
import { cn } from '@/lib/utils';

import { useLiveUpdates, type LiveState } from './live-updates';

const labels: Record<LiveState, { text: string; title: string }> = {
  live: { text: 'Live', title: 'Live updates: pages refresh as soon as new data is collected.' },
  reconnecting: { text: 'Reconnecting…', title: 'The live connection dropped; trying again.' },
  polling: {
    text: 'Updates every 30 s',
    title: 'No live connection: pages refresh on their own timers until it is back.',
  },
};

/** The header's live-updates indicator (F-026): follows the chosen connection and shows how pages stay fresh. */
export function LiveStatus() {
  const { current } = useSelectedConnection();
  const state = useLiveUpdates(current?.id);
  if (current === undefined) {
    return null;
  }
  return <LiveStatusView state={state} />;
}

/** The indicator for one state: always an icon and words; it moves only when motion is allowed. */
export function LiveStatusView({ state }: { state: LiveState }) {
  const { text, title } = labels[state];
  return (
    <p
      role="status"
      title={title}
      data-state={state}
      className={cn(
        'inline-flex items-center gap-2 rounded-full border px-3 py-1 text-xs font-medium whitespace-nowrap',
        state === 'live' ? 'border-success/40 text-success' : 'border-glass-border text-muted-foreground',
      )}
    >
      <StateIcon state={state} />
      {text}
    </p>
  );
}

function StateIcon({ state }: { state: LiveState }) {
  if (state === 'live') {
    return (
      <span aria-hidden="true" className="relative inline-flex size-3.5 items-center justify-center">
        <span className="absolute inline-flex size-2.5 rounded-full bg-success opacity-60 motion-safe:animate-ping" />
        <Radio className="relative size-3.5" />
      </span>
    );
  }
  if (state === 'reconnecting') {
    return <LoaderCircle aria-hidden="true" className="size-3.5 motion-safe:animate-spin" />;
  }
  return <TimerReset aria-hidden="true" className="size-3.5" />;
}
