import { useNow } from '@/lib/use-now';

const format = new Intl.DateTimeFormat(undefined, {
  weekday: 'short',
  day: 'numeric',
  month: 'short',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
});

/** The current date and time at the header's left (F-034), in the viewer's time zone, moving on each minute. */
export function HeaderClock() {
  const now = new Date(useNow(60_000));
  return (
    <time
      dateTime={now.toISOString()}
      className="text-sm whitespace-nowrap text-muted-foreground tabular-nums"
    >
      {format.format(now)}
    </time>
  );
}
