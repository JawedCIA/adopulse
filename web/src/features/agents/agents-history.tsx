import { Activity, CircleOff, Cpu, Layers, PowerOff, Server, Wifi } from 'lucide-react';
import { useMemo, useState } from 'react';

import { SortHeader } from '@/components/sort-header';
import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import type { CollectionFreshness, PoolSummary } from '@/features/ops/api';
import { ErrorPanel, Loading } from '@/features/ops/board-states';
import { oldestAsOf } from '@/features/ops/freshness';
import { sliceLabel } from '@/features/queue/wait-chart-options';
import { themeColor } from '@/lib/charts';
import { Chart, useThemeValues } from '@/lib/charts/chart';
import { sortRows, useTableSort } from '@/lib/table-sort';

import { capacityOrder } from './capacity-options';
import {
  historyRanges,
  historyRangeText,
  useAgentsLoad,
  useAgentsTimeline,
  type AgentLoadResponse,
  type AgentTimelineResponse,
  type HistoryRange,
} from './history-api';
import {
  formatAverage,
  formatShare,
  LOAD_TOP,
  loadOptions,
  timelineOptions,
  topAgents,
  type HistoryColors,
} from './history-options';

function readColors(): HistoryColors {
  return {
    busy: themeColor('--app-chart-1', '#00876a'),
    idle: themeColor('--app-chart-2', '#4c58d9'),
    offline: themeColor('--app-chart-3', '#c2352b'),
    disabled: themeColor('--app-chart-neutral', '#858399'),
    text: themeColor('--ap-fg', '#0a0540'),
    muted: themeColor('--app-muted-fg', '#4b4873'),
    grid: themeColor('--app-border', 'rgba(10, 5, 64, 0.1)'),
    surface: themeColor('--ap-surface', '#ffffff'),
  };
}

const timeFormat = new Intl.DateTimeFormat(undefined, { hour: '2-digit', minute: '2-digit' });

/** The whole server's agents at a glance (F-084), from the latest snapshot; the pool chips never narrow it. */
export function AgentSummary({
  pools,
  freshness,
}: {
  pools: PoolSummary[];
  freshness: CollectionFreshness[];
}) {
  const sum = (pick: (pool: PoolSummary) => number) => pools.reduce((total, pool) => total + pick(pool), 0);
  const online = sum((pool) => pool.online);
  const busy = sum((pool) => pool.busy);
  const asOf = oldestAsOf(freshness);
  const tiles = [
    { label: 'Pools', value: pools.length, icon: Layers, detail: undefined },
    { label: 'Agents', value: sum((pool) => pool.total), icon: Server, detail: undefined },
    { label: 'Online', value: online, icon: Wifi, detail: undefined },
    {
      label: 'Busy now',
      value: busy,
      icon: Activity,
      detail: online === 0 ? undefined : `${String(Math.round((busy / online) * 100))}% of online`,
    },
    { label: 'Offline', value: sum((pool) => pool.offline), icon: CircleOff, detail: undefined },
    { label: 'Disabled', value: sum((pool) => pool.disabled), icon: PowerOff, detail: undefined },
  ];

  return (
    <section
      aria-label="All agents on the server"
      className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-6"
    >
      {tiles.map((tile) => (
        <GlassCard key={tile.label}>
          <div className="flex flex-col gap-1 p-4">
            <span className="flex items-center gap-1.5 text-xs text-muted-foreground">
              <tile.icon aria-hidden="true" className="size-3.5" />
              {tile.label}
            </span>
            <span className="text-2xl font-semibold tabular-nums">{tile.value.toLocaleString()}</span>
            {tile.detail === undefined ? null : (
              <span className="text-xs text-muted-foreground">{tile.detail}</span>
            )}
            {asOf === null ? null : (
              <span className="text-xs text-muted-foreground">
                as of <time dateTime={asOf}>{timeFormat.format(Date.parse(asOf))}</time>
              </span>
            )}
          </div>
        </GlassCard>
      ))}
    </section>
  );
}

function RangePicker({ range, onChange }: { range: HistoryRange; onChange: (range: HistoryRange) => void }) {
  return (
    <div role="group" aria-label="Range" className="flex gap-1">
      {historyRanges.map((candidate) => (
        <Button
          key={candidate}
          size="sm"
          variant={candidate === range ? 'primary' : 'outline'}
          aria-pressed={candidate === range}
          onClick={() => {
            onChange(candidate);
          }}
        >
          {candidate}
        </Button>
      ))}
    </div>
  );
}

function TableToggle({ asTable, onToggle }: { asTable: boolean; onToggle: () => void }) {
  return (
    <Button size="sm" variant="outline" onClick={onToggle}>
      {asTable ? 'Show as chart' : 'Show as table'}
    </Button>
  );
}

/** Agents per state over time for the chosen pool or all pools (F-084), stacked in the donut's colors. */
export function AgentsOverTime({
  connectionId,
  pool,
  scope,
}: {
  connectionId: string;
  pool: { poolId: number } | undefined;
  /** "all pools" or the pool's name. */
  scope: string;
}) {
  const [range, setRange] = useState<HistoryRange>('24h');
  const [asTable, setAsTable] = useState(false);
  const timeline = useAgentsTimeline(connectionId, range, pool);

  return (
    <GlassCard className="h-full">
      <section aria-labelledby="agents-over-time" className="flex h-full flex-col gap-4 p-6">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h2 id="agents-over-time" className="text-lg font-semibold">
            Agents over time
          </h2>
          <div className="flex flex-wrap items-center gap-3">
            <RangePicker range={range} onChange={setRange} />
            <TableToggle
              asTable={asTable}
              onToggle={() => {
                setAsTable(!asTable);
              }}
            />
          </div>
        </div>
        {timeline.isPending ? (
          <Loading label="Loading agents over time" plain />
        ) : timeline.isError ? (
          <ErrorPanel
            message="Agents over time could not be loaded."
            onRetry={() => void timeline.refetch()}
            plain
          />
        ) : timeline.data.asOf === null ? (
          <p className="text-sm text-muted-foreground">{`No agents collected in the last ${historyRangeText[timeline.data.range]}.`}</p>
        ) : asTable ? (
          <TimelineTable data={timeline.data} />
        ) : (
          <TimelineChart data={timeline.data} scope={scope} />
        )}
      </section>
    </GlassCard>
  );
}

function TimelineChart({ data, scope }: { data: AgentTimelineResponse; scope: string }) {
  const colors = useThemeValues(readColors);
  const options = useMemo(() => timelineOptions(data, colors), [data, colors]);
  const latest = [...data.slices].reverse().find((slice) => slice.busy !== null);
  const label =
    `Agents over the last ${historyRangeText[data.range]} for ${scope}, stacked by state` +
    (latest === undefined
      ? ''
      : `; latest: ${capacityOrder.map((state) => `${formatAverage(latest[state.key])} ${state.name.toLowerCase()}`).join(', ')}`);
  return <Chart options={options} label={label} height={240} />;
}

function TimelineTable({ data }: { data: AgentTimelineResponse }) {
  const columns = ['time', ...capacityOrder.map((state) => state.key)] as const;
  const { sort, toggle, ariaSort } = useTableSort('agents-timeline', columns);
  const slices = sortRows(data.slices, sort, (slice, column) =>
    column === 'time' ? new Date(slice.start) : slice[column as (typeof capacityOrder)[number]['key']],
  );
  return (
    <div className="max-h-96 overflow-auto">
      <table className="w-full text-sm">
        <caption className="sr-only">Average agents per state in each time slice</caption>
        <thead>
          <tr className="text-left text-muted-foreground">
            {columns.map((column, index) => (
              <SortHeader
                key={column}
                sorted={ariaSort(column)}
                onToggle={() => {
                  toggle(column);
                }}
                align={column === 'time' ? 'left' : 'right'}
                className={index === columns.length - 1 ? 'px-0' : 'px-0 pr-4'}
              >
                {column === 'time' ? 'Time' : capacityOrder.find((state) => state.key === column)?.name}
              </SortHeader>
            ))}
          </tr>
        </thead>
        <tbody>
          {slices.map((slice) => (
            <tr key={slice.start} className="border-t border-border">
              <td className="py-2 pr-4">{sliceLabel(Date.parse(slice.start), data.sliceSeconds)}</td>
              {capacityOrder.map((state, index) => (
                <td
                  key={state.key}
                  className={`py-2 text-right tabular-nums ${index === capacityOrder.length - 1 ? '' : 'pr-4'}`}
                >
                  {formatAverage(slice[state.key])}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/** Which agents take the most jobs, for the chosen pool or all pools (F-084). */
export function AgentLoadPanel({
  connectionId,
  pool,
  scope,
}: {
  connectionId: string;
  pool: { poolId: number } | undefined;
  scope: string;
}) {
  const [range, setRange] = useState<HistoryRange>('24h');
  const [asTable, setAsTable] = useState(false);
  const load = useAgentsLoad(connectionId, range, pool);

  return (
    <GlassCard>
      <section aria-labelledby="agent-load" className="flex flex-col gap-4 p-6">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h2 id="agent-load" className="flex items-center gap-2 text-lg font-semibold">
            <Cpu aria-hidden="true" className="size-4.5" />
            Load per agent
          </h2>
          <div className="flex flex-wrap items-center gap-3">
            <RangePicker range={range} onChange={setRange} />
            <TableToggle
              asTable={asTable}
              onToggle={() => {
                setAsTable(!asTable);
              }}
            />
          </div>
        </div>
        {load.isPending ? (
          <Loading label="Loading load per agent" plain />
        ) : load.isError ? (
          <ErrorPanel
            message="Load per agent could not be loaded."
            onRetry={() => void load.refetch()}
            plain
          />
        ) : load.data.agents.length === 0 ? (
          <p className="text-sm text-muted-foreground">{`No agents collected in the last ${historyRangeText[load.data.range]}.`}</p>
        ) : (
          <>
            <p className="text-sm text-muted-foreground">
              {`${load.data.jobs.toLocaleString()} jobs in the last ${historyRangeText[load.data.range]}`}
              {load.data.notRecorded === 0
                ? '.'
                : `; ${load.data.notRecorded.toLocaleString()} of them ran before AdoPulse recorded which agent took a job, so they are not counted per agent.`}
            </p>
            {asTable ? <LoadTable data={load.data} /> : <LoadChart data={load.data} scope={scope} />}
          </>
        )}
      </section>
    </GlassCard>
  );
}

function LoadChart({ data, scope }: { data: AgentLoadResponse; scope: string }) {
  const colors = useThemeValues(readColors);
  const options = useMemo(() => loadOptions(data, colors), [data, colors]);
  const top = topAgents(data);
  const label = `Jobs per agent over the last ${historyRangeText[data.range]} for ${scope}, the ${String(top.length)} busiest: ${top
    .map((agent) => `${agent.agentName} ${String(agent.jobs)}`)
    .join(', ')}`;
  return (
    <>
      <Chart options={options} label={label} height={Math.max(120, top.length * 28 + 24)} />
      {data.agents.length > LOAD_TOP ? (
        <p className="text-xs text-muted-foreground">{`The ${String(LOAD_TOP)} agents with most jobs; Show as table lists all ${String(data.agents.length)}.`}</p>
      ) : null}
    </>
  );
}

function LoadTable({ data }: { data: AgentLoadResponse }) {
  const columns = ['agent', 'pool', 'jobs', 'busy'] as const;
  const { sort, toggle, ariaSort } = useTableSort('agent-load', columns);
  const agents = sortRows(data.agents, sort, (agent, column) =>
    column === 'agent'
      ? agent.agentName
      : column === 'pool'
        ? agent.poolName
        : column === 'jobs'
          ? agent.jobs
          : agent.busyShare,
  );
  const names: Record<(typeof columns)[number], string> = {
    agent: 'Agent',
    pool: 'Pool',
    jobs: 'Jobs',
    busy: 'Busy share',
  };
  return (
    <div className="max-h-96 overflow-auto">
      <table className="w-full text-sm">
        <caption className="sr-only">Jobs and busy share per agent</caption>
        <thead>
          <tr className="text-left text-muted-foreground">
            {columns.map((column, index) => (
              <SortHeader
                key={column}
                sorted={ariaSort(column)}
                onToggle={() => {
                  toggle(column);
                }}
                align={column === 'agent' || column === 'pool' ? 'left' : 'right'}
                className={index === columns.length - 1 ? 'px-0' : 'px-0 pr-4'}
              >
                {names[column]}
              </SortHeader>
            ))}
          </tr>
        </thead>
        <tbody>
          {agents.map((agent) => (
            <tr key={`${String(agent.poolId)}/${String(agent.agentId)}`} className="border-t border-border">
              <td className="py-2 pr-4">{agent.agentName}</td>
              <td className="py-2 pr-4">{agent.poolName}</td>
              <td className="py-2 pr-4 text-right tabular-nums">{agent.jobs.toLocaleString()}</td>
              <td className="py-2 text-right tabular-nums">{formatShare(agent.busyShare)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
