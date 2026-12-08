import type { WallToday } from './api';
import { wallType } from './wall-layout';

const number = new Intl.NumberFormat('en');

function count(value: number | null | undefined): string {
  return value === null || value === undefined ? '–' : number.format(value);
}

/**
 * People active (F-086), in the last hour (this clock hour and the previous one) and since the viewer's midnight.
 * Activity, never "online": Azure DevOps cannot say who is signed in. The platform's size is in the inventory ribbon.
 */
export function PlatformStrip({ today }: { today: WallToday | undefined }) {
  return (
    <section
      aria-labelledby="wall-platform"
      className="rounded-2xl border border-glass-border bg-glass px-[calc(2*var(--wu))] py-[calc(0.4*var(--wu))]"
    >
      <h2 id="wall-platform" className="sr-only">
        People active
      </h2>
      <dl className="grid grid-cols-2 gap-x-[calc(2.5*var(--wu))]">
        <Item
          label="People active, last hour"
          value={count(today?.activeUsersLastHour)}
          note="people active, this hour and the last"
        />
        <Item label="People active today" value={count(today?.activeUsersToday)} note="people active today" />
      </dl>
    </section>
  );
}

function Item({ label, value, note }: { label: string; value: string; note: string }) {
  return (
    <div className="flex min-w-0 items-baseline gap-[calc(1*var(--wu))]">
      <dt className="sr-only">{label}</dt>
      <dd className="flex min-w-0 items-baseline gap-[calc(1*var(--wu))]">
        <span className="font-bold leading-tight tabular-nums" style={{ fontSize: wallType.figure }}>
          {value}
        </span>
        <span className="truncate text-muted-foreground" style={{ fontSize: wallType.small }}>
          {note}
        </span>
      </dd>
    </div>
  );
}
