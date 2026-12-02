import { ArrowDown, ArrowRight, ArrowUp } from 'lucide-react';
import { useMemo, useState } from 'react';

import { Button } from '@/components/ui/button';
import { HelpTip } from '@/components/help-tip';
import { SortHeader } from '@/components/sort-header';
import { GlassCard } from '@/components/ui/glass-card';
import { durationSince } from '@/features/agents/format';
import { overviewHelp, type HelpEntry } from '@/features/help/help-text';
import { ErrorPanel, Loading } from '@/features/ops/board-states';
import { themeColor } from '@/lib/charts';
import { Chart, useThemeValues } from '@/lib/charts/chart';
import { sortRows, useTableSort } from '@/lib/table-sort';

import type { TimelinePoint, TimelineResponse } from './api';
import {
  activityOptions,
  activitySeries,
  hourChange,
  minuteLabel,
  prefersReducedMotion,
  resultsOptions,
  sparklineOptions,
  type TimelineColors,
} from './timeline-options';

/** The live charts' colors from the theme tokens, read again when the theme changes. */
export function useTimelineColors(): TimelineColors {
  return useThemeValues(() => ({
    queued: themeColor('--app-cat-resolved', '#b87700'),
    busy: themeColor('--app-chart-1', '#00876a'),
    idle: themeColor('--app-chart-2', '#4c58d9'),
    offline: themeColor('--app-chart-3', '#c2352b'),
    running: themeColor('--app-cat-inprogress', '#cc4d8c'),
    wait: themeColor('--app-chart-neutral', '#858399'),
    succeeded: themeColor('--app-chart-1', '#00876a'),
    failed: themeColor('--app-chart-3', '#c2352b'),
    text: themeColor('--ap-fg', '#14142b'),
    muted: themeColor('--app-muted-fg', '#5c5c76'),
    grid: themeColor('--app-glass-border', '#d9d9e3'),
    surface: themeColor('--ap-surface', '#ffffff'),
  }));
}

const show = (value: number | null) => (value === null ? '–' : String(value));

type Timeline = {
  isPending: boolean;
  isError: boolean;
  data: TimelineResponse | undefined;
  refetch: () => unknown;
};

/**
 * The Overview's "Live" section (F-070): activity over the last hour as lines that move on as each minute arrives, and
 * runs finished per minute as bars, each with "as of", a text label, and a table view.
 */
export function LiveSection({ timeline }: { timeline: Timeline }) {
  return (
    <section aria-label="Live" className="flex min-w-0 flex-col gap-3">
      <div className="flex items-center gap-2">
        <span className="relative flex size-2.5">
          <span className="absolute inline-flex size-full rounded-full bg-success opacity-60 motion-safe:animate-ping" />
          <span className="relative inline-flex size-2.5 rounded-full bg-success" />
        </span>
        <h2 className="flex items-center gap-1.5 text-base font-semibold">
          Live
          <HelpTip name={overviewHelp.live.name}>{overviewHelp.live.text}</HelpTip>
        </h2>
        {timeline.data?.asOf ? (
          <span className="text-xs text-muted-foreground">{`as of ${durationSince(timeline.data.asOf)} ago · the last hour, a minute at a time`}</span>
        ) : null}
      </div>
      {render()}
    </section>
  );

  function render() {
    if (timeline.isPending) {
      return <Loading label="Loading live charts" />;
    }
    if (timeline.isError || timeline.data === undefined) {
      return (
        <ErrorPanel message="The live charts could not be loaded." onRetry={() => void timeline.refetch()} />
      );
    }
    const points = timeline.data.points;
    const empty = points.every(
      (point) =>
        activitySeries.every((series) => point[series.key] === null) &&
        point.succeeded === null &&
        point.p95WaitSeconds === null,
    );
    if (empty) {
      return (
        <GlassCard>
          <p className="p-5 text-sm text-muted-foreground">
            Not collected yet. The charts fill in a minute at a time once the collector has run.
          </p>
        </GlassCard>
      );
    }
    return (
      <div className="grid min-w-0 grid-cols-1 gap-4 xl:grid-cols-5">
        <div className="min-w-0 xl:col-span-3">
          <ActivityCard points={points} />
        </div>
        <div className="min-w-0 xl:col-span-2">
          <ResultsCard points={points} />
        </div>
      </div>
    );
  }
}

function ActivityCard({ points }: { points: TimelinePoint[] }) {
  const [asTable, setAsTable] = useState(false);
  const colors = useTimelineColors();
  const options = useMemo(() => activityOptions(points, colors, prefersReducedMotion()), [points, colors]);
  const missing = activitySeries
    .filter((series) => points.every((point) => point[series.key] === null))
    .map((series) => series.name);
  const last = [...points].reverse().find((point) => point.busy !== null || point.queued !== null);
  const label = last
    ? `Activity over the last hour. At ${minuteLabel(last.minute)}: ${show(last.queued)} queued, ${show(last.busy)} busy, ${show(last.idle)} idle, ${show(last.offline)} offline agents, ${show(last.running)} running.`
    : 'Activity over the last hour.';
  return (
    <ChartCard
      title="Activity"
      help={overviewHelp.activity}
      asTable={asTable}
      onToggle={() => {
        setAsTable(!asTable);
      }}
    >
      {missing.length > 0 ? (
        <p className="text-xs text-muted-foreground">{`No data this hour for: ${missing.join(', ')}.`}</p>
      ) : null}
      {asTable ? (
        <MinuteTable
          sortKey="activity"
          caption="Activity per minute"
          headings={[...activitySeries.map((series) => series.name), 'p95 wait (min)']}
          columnIds={[...activitySeries.map((series) => series.key), 'p95Wait']}
          points={points}
          cells={(point) => [
            ...activitySeries.map((series) => show(point[series.key])),
            point.p95WaitSeconds === null ? '–' : (point.p95WaitSeconds / 60).toFixed(1),
          ]}
          values={(point) => [...activitySeries.map((series) => point[series.key]), point.p95WaitSeconds]}
        />
      ) : (
        <Chart options={options} label={label} height={260} />
      )}
    </ChartCard>
  );
}

function ResultsCard({ points }: { points: TimelinePoint[] }) {
  const [asTable, setAsTable] = useState(false);
  const colors = useTimelineColors();
  const options = useMemo(() => resultsOptions(points, colors, prefersReducedMotion()), [points, colors]);
  const succeeded = points.reduce((sum, point) => sum + (point.succeeded ?? 0), 0);
  const failed = points.reduce((sum, point) => sum + (point.failed ?? 0), 0);
  const noRuns = points.every((point) => point.succeeded === null);
  return (
    <ChartCard
      title="Results per minute"
      help={overviewHelp.results}
      asTable={asTable}
      onToggle={() => {
        setAsTable(!asTable);
      }}
    >
      {noRuns ? (
        <p className="text-xs text-muted-foreground">No pipeline runs collected this hour.</p>
      ) : asTable ? (
        <MinuteTable
          sortKey="results"
          caption="Runs finished per minute"
          headings={['Succeeded', 'Failed']}
          columnIds={['succeeded', 'failed']}
          points={points}
          cells={(point) => [show(point.succeeded), show(point.failed)]}
          values={(point) => [point.succeeded, point.failed]}
        />
      ) : (
        <Chart
          options={options}
          label={`Runs finished per minute over the last hour: ${String(succeeded)} succeeded, ${String(failed)} failed.`}
          height={260}
        />
      )}
    </ChartCard>
  );
}

function ChartCard({
  title,
  help,
  asTable,
  onToggle,
  children,
}: {
  title: string;
  help: HelpEntry;
  asTable: boolean;
  onToggle: () => void;
  children: React.ReactNode;
}) {
  return (
    <GlassCard className="min-w-0">
      <section aria-label={title} className="flex min-w-0 flex-col gap-3 p-5">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h3 className="flex items-center gap-1.5 text-sm font-semibold">
            {title}
            <HelpTip name={help.name}>{help.text}</HelpTip>
          </h3>
          <Button variant="outline" size="sm" onClick={onToggle}>
            {asTable ? 'Show as chart' : 'Show as table'}
          </Button>
        </div>
        {children}
      </section>
    </GlassCard>
  );
}

/** A live chart as a table: newest minute first, or sorted by a column (F-080) under its own key in the address. */
function MinuteTable({
  sortKey,
  caption,
  headings,
  columnIds,
  points,
  cells,
  values,
}: {
  sortKey: string;
  caption: string;
  headings: string[];
  /** Each value column's id in the address, in the order of the headings. */
  columnIds: string[];
  points: TimelinePoint[];
  cells: (point: TimelinePoint) => string[];
  /** Each cell's value to sort by, in the order of the headings. */
  values: (point: TimelinePoint) => (number | null)[];
}) {
  const { sort, toggle, ariaSort } = useTableSort(sortKey, ['minute', ...columnIds]);
  const rows = sortRows([...points].reverse(), sort, (point, column) =>
    column === 'minute' ? new Date(point.minute) : values(point)[columnIds.indexOf(column)],
  );
  return (
    <div className="max-h-72 overflow-auto">
      <table className="w-full text-left text-sm">
        <caption className="sr-only">{caption}</caption>
        <thead>
          <tr className="border-b border-glass-border">
            <SortHeader
              sorted={ariaSort('minute')}
              onToggle={() => {
                toggle('minute');
              }}
              className="px-2 py-1.5"
            >
              Minute
            </SortHeader>
            {headings.map((heading, index) => {
              const id = columnIds[index] ?? heading;
              return (
                <SortHeader
                  key={heading}
                  sorted={ariaSort(id)}
                  onToggle={() => {
                    toggle(id);
                  }}
                  className="px-2 py-1.5"
                >
                  {heading}
                </SortHeader>
              );
            })}
          </tr>
        </thead>
        <tbody>
          {rows.map((point) => (
            <tr key={point.minute} className="border-b border-glass-border last:border-0">
              <th scope="row" className="px-2 py-1 font-normal tabular-nums">
                {minuteLabel(point.minute)}
              </th>
              {cells(point).map((cell, index) => (
                <td key={headings[index]} className="px-2 py-1 tabular-nums">
                  {cell}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/**
 * A key figure's last hour (F-070): a sparkline and the change since an hour ago in words with an arrow, never color
 * alone. Nothing when there is no data at both ends of the hour.
 */
export function HourTrend({
  values,
  minutes,
  format,
  label,
  color,
}: {
  values: (number | null)[];
  minutes: string[];
  format: (value: number) => string;
  label: string;
  color: string;
}) {
  const colors = useTimelineColors();
  const options = useMemo(
    () => sparklineOptions({ values, minutes, format, color, colors, reducedMotion: prefersReducedMotion() }),
    // The format is fixed for each tile.
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [values, minutes, color, colors],
  );
  // The sparkline as soon as there is data; the change in words only with data at both ends of the hour.
  if (values.every((value) => value === null)) {
    return null;
  }
  const change = hourChange(values);
  return (
    <div className="flex flex-col gap-1">
      <Chart options={options} label={`${label} over the last hour`} height={36} />
      {change === null ? (
        <p className="text-xs text-muted-foreground">change shown after an hour of data</p>
      ) : (
        <ChangeWords
          before={format(change.before)}
          now={format(change.now)}
          up={change.now > change.before}
        />
      )}
    </div>
  );
}

function ChangeWords({ before, now, up }: { before: string; now: string; up: boolean }) {
  const same = before === now;
  const Icon = same ? ArrowRight : up ? ArrowUp : ArrowDown;
  return (
    <p className="inline-flex items-center gap-1 text-xs text-muted-foreground">
      <Icon aria-hidden="true" className="size-3.5" />
      {same ? 'same as an hour ago' : `${up ? 'up' : 'down'} from ${before} an hour ago`}
    </p>
  );
}
