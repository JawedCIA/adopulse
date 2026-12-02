import {
  ChevronDown,
  ClipboardList,
  Database,
  FlaskConical,
  FolderGit2,
  GitMerge,
  Layers,
  Rocket,
  Server,
  TestTubeDiagonal,
  Users,
  Workflow,
  type LucideIcon,
} from 'lucide-react';
import { useEffect, useState } from 'react';
import { Link } from 'react-router';

import { HelpTip } from '@/components/help-tip';
import { SortHeader } from '@/components/sort-header';
import { GlassCard } from '@/components/ui/glass-card';
import { durationSince } from '@/features/agents/format';
import { inventoryHelp, type HelpEntry } from '@/features/help/help-text';
import { sortRows, useTableSort } from '@/lib/table-sort';
import { cn } from '@/lib/utils';

import { useInventory, type InventoryFigure, type InventoryResponse } from './api';

const number = new Intl.NumberFormat();
const percent = new Intl.NumberFormat(undefined, { style: 'percent', maximumFractionDigits: 1 });
const sinceDate = new Intl.DateTimeFormat(undefined, { day: 'numeric', month: 'short' });

const statusWords: Record<Exclude<InventoryFigure['status'], 'ready'>, string> = {
  notCollected: 'Not collected yet',
  notPermitted: 'Not permitted for this connection',
  notAvailable: 'Not available on this server',
};

/**
 * The platform inventory band (F-076): the whole server at a glance, at the top of the Overview. Each tile has a big
 * number that counts up when it loads (the final number at once under reduced motion, and always for screen
 * readers), a help tip, and a link to the page with the details; under the tiles, the counts per collection.
 */
export function InventoryBand({ connectionId }: { connectionId: string }) {
  const inventory = useInventory(connectionId);
  if (inventory.isPending) {
    return (
      <section
        aria-label="Platform inventory"
        aria-busy="true"
        className="grid grid-cols-2 gap-3 md:grid-cols-4 xl:grid-cols-6"
      >
        <span className="sr-only">Loading the platform inventory…</span>
        {Array.from({ length: 12 }, (_, index) => (
          <div key={index} className="h-24 animate-pulse rounded-xl bg-glass-border/60" />
        ))}
      </section>
    );
  }
  if (inventory.isError) {
    return (
      <p role="alert" className="text-sm text-muted-foreground">
        The platform inventory could not be loaded; it will try again in a minute.
      </p>
    );
  }
  return <Band data={inventory.data} />;
}

function Band({ data }: { data: InventoryResponse }) {
  const { totals } = data;
  const pipelines = sum(totals.buildPipelines, totals.releasePipelines);
  return (
    <section aria-label="Platform inventory" className="flex min-w-0 flex-col gap-3">
      <ul className="grid grid-cols-1 gap-3 sm:grid-cols-2 md:grid-cols-3 xl:grid-cols-6">
        <Tile
          icon={Database}
          label="Collections"
          figure={{ status: 'ready', asOf: null, value: data.collections, since: null }}
          note={`${number.format(data.collectionsAnswering)} answering`}
          to="/platform"
          help={inventoryHelp.collections}
        />
        <Tile
          icon={Layers}
          label="Team projects"
          figure={totals.teamProjects}
          note={readyNote(totals.activeTeamProjects, (value) => `${number.format(value)} active in 6 months`)}
          to="/platform"
          help={{
            ...inventoryHelp.teamProjects,
            text: `${inventoryHelp.teamProjects.text} The number is now ${String(data.activeCommitThreshold)}.`,
          }}
        />
        <Tile
          icon={Server}
          label="Agents"
          figure={totals.agents}
          note={readyNote(
            totals.agentsOnline,
            (value) =>
              `${number.format(value)} online · ${totals.pools.value === null ? '–' : number.format(totals.pools.value)} pools`,
          )}
          to="/agents"
          help={inventoryHelp.agents}
        />
        <Tile
          icon={Workflow}
          label="Pipelines"
          figure={pipelines}
          note={
            totals.buildPipelines.status === 'ready'
              ? `${number.format(totals.buildPipelines.value ?? 0)} build · ${number.format(totals.releasePipelines.value ?? 0)} release`
              : undefined
          }
          to="/pipelines"
          help={inventoryHelp.pipelines}
        />
        <Tile
          icon={FolderGit2}
          label="Repositories"
          figure={totals.repositories}
          to="/pull-requests"
          help={inventoryHelp.repositories}
        />
        <Tile
          icon={ClipboardList}
          label="Work items"
          figure={totals.workItems}
          to="/work-items"
          help={inventoryHelp.workItems}
        />
        <Tile
          icon={TestTubeDiagonal}
          label="Test cases"
          figure={totals.testCases}
          to="/tests"
          help={inventoryHelp.testCases}
        />
        <Tile
          icon={Workflow}
          label="Pipeline runs (30 days)"
          figure={totals.pipelineRuns30d}
          to="/trends"
          help={inventoryHelp.runs}
        />
        <Tile
          icon={GitMerge}
          label="Pull requests merged (30 days)"
          figure={totals.pullRequestsMerged30d}
          to="/pull-requests"
          help={inventoryHelp.pullRequests}
        />
        <Tile
          icon={FlaskConical}
          label="Test runs (30 days)"
          figure={totals.testRuns30d}
          note={
            totals.testPassRate30d === null ? undefined : `${percent.format(totals.testPassRate30d)} passed`
          }
          to="/tests"
          help={inventoryHelp.testRuns}
        />
        <Tile
          icon={Users}
          label="Active users (30 days)"
          figure={totals.activeUsers30d}
          to="/usage"
          help={inventoryHelp.users}
        />
        <Tile
          icon={Rocket}
          label="Deployments (30 days)"
          figure={totals.deployments30d}
          to="/environments"
          help={inventoryHelp.deployments}
        />
      </ul>
      {data.byCollection.length > 1 ? <ByCollection data={data} /> : null}
    </section>
  );
}

function Tile({
  icon: Icon,
  label,
  figure,
  note,
  to,
  help,
}: {
  icon: LucideIcon;
  label: string;
  figure: InventoryFigure;
  note?: string | undefined;
  to: string;
  help: HelpEntry;
}) {
  const ready = figure.status === 'ready' && figure.value !== null;
  return (
    // The tip sits beside the link, never inside it (F-071).
    <li className="relative">
      <Link
        to={to}
        className="flex h-full min-w-0 flex-col gap-1 rounded-xl border border-glass-border bg-glass px-4 py-3 pr-9 transition-colors hover:border-accent/50"
      >
        <span className="flex items-center gap-2 text-xs text-muted-foreground">
          <Icon aria-hidden="true" className="size-4 shrink-0" />
          <span className="min-w-0 truncate">{label}</span>
        </span>
        {ready ? (
          <CountUp value={figure.value ?? 0} />
        ) : (
          <span className="text-2xl font-semibold text-muted-foreground">–</span>
        )}
        <span className="text-xs text-muted-foreground">
          {figure.status === 'ready' ? (note ?? asOfNote(figure)) : statusWords[figure.status]}
        </span>
        {figure.since === null ? null : (
          <span className="text-xs text-warning">{`Since ${sinceDate.format(new Date(figure.since))}, when collection began`}</span>
        )}
      </Link>
      <HelpTip name={help.name} className="absolute top-3 right-3">
        {help.text}
      </HelpTip>
    </li>
  );
}

/** A number that counts up from 0 when it first shows; at once under reduced motion. Screen readers get the number. */
function CountUp({ value }: { value: number }) {
  // Under reduced motion (or without animation frames) the final number shows at once; only the animation is state.
  const still = prefersReducedMotion() || typeof window.requestAnimationFrame !== 'function';
  const [shown, setShown] = useState(0);
  useEffect(() => {
    if (still) {
      return undefined;
    }
    const started = performance.now();
    let frame = 0;
    const step = (now: number) => {
      const progress = Math.min(1, (now - started) / 800);
      setShown(Math.round(value * (1 - (1 - progress) ** 3)));
      if (progress < 1) {
        frame = window.requestAnimationFrame(step);
      }
    };
    frame = window.requestAnimationFrame(step);
    return () => {
      window.cancelAnimationFrame(frame);
    };
  }, [value, still]);
  return (
    <span className="text-2xl font-semibold tabular-nums">
      <span aria-hidden="true">{number.format(still ? value : shown)}</span>
      <span className="sr-only">{number.format(value)}</span>
    </span>
  );
}

function prefersReducedMotion(): boolean {
  return (
    typeof window.matchMedia === 'function' && window.matchMedia('(prefers-reduced-motion: reduce)').matches
  );
}

/** The per-collection counts, folded away until asked for. */
function ByCollection({ data }: { data: InventoryResponse }) {
  const [open, setOpen] = useState(false);
  const columns: {
    id: string;
    label: string;
    value: (counts: InventoryResponse['byCollection'][number]['counts']) => InventoryFigure;
  }[] = [
    { id: 'teamProjects', label: 'Team projects', value: (counts) => counts.teamProjects },
    {
      id: 'pipelines',
      label: 'Pipelines',
      value: (counts) => sum(counts.buildPipelines, counts.releasePipelines),
    },
    { id: 'repositories', label: 'Repositories', value: (counts) => counts.repositories },
    { id: 'workItems', label: 'Work items', value: (counts) => counts.workItems },
    { id: 'runs', label: 'Runs (30 d)', value: (counts) => counts.pipelineRuns30d },
    { id: 'prsMerged', label: 'PRs merged (30 d)', value: (counts) => counts.pullRequestsMerged30d },
    { id: 'testRuns', label: 'Test runs (30 d)', value: (counts) => counts.testRuns30d },
    { id: 'users', label: 'Users (30 d)', value: (counts) => counts.activeUsers30d },
    { id: 'deployments', label: 'Deployments (30 d)', value: (counts) => counts.deployments30d },
  ];
  const { sort, toggle, ariaSort } = useTableSort('by-collection', [
    'collection',
    ...columns.map((column) => column.id),
  ]);
  const rows = sortRows(data.byCollection, sort, (row, id) => {
    if (id === 'collection') {
      return row.collection;
    }
    const figure = columns.find((column) => column.id === id)?.value(row.counts);
    return figure?.status === 'ready' ? figure.value : null;
  });
  return (
    <GlassCard className="min-w-0">
      <div className="flex min-w-0 flex-col gap-3 p-4">
        <button
          type="button"
          aria-expanded={open}
          aria-controls="inventory-by-collection"
          onClick={() => {
            setOpen((current) => !current);
          }}
          className="inline-flex w-fit items-center gap-2 text-sm font-semibold"
        >
          <ChevronDown
            aria-hidden="true"
            className={cn('size-4 transition-transform motion-reduce:transition-none', open && 'rotate-180')}
          />
          By collection
        </button>
        {open ? (
          <div id="inventory-by-collection" className="min-w-0 overflow-x-auto">
            <table className="w-full text-left text-sm">
              <caption className="sr-only">Inventory by collection</caption>
              <thead>
                <tr className="border-b border-glass-border text-xs text-muted-foreground">
                  <SortHeader
                    sorted={ariaSort('collection')}
                    onToggle={() => {
                      toggle('collection');
                    }}
                    className="px-0 pr-4"
                  >
                    Collection
                  </SortHeader>
                  {columns.map((column) => (
                    <SortHeader
                      key={column.id}
                      sorted={ariaSort(column.id)}
                      onToggle={() => {
                        toggle(column.id);
                      }}
                      align="right"
                      className="px-0 pr-4"
                    >
                      {column.label}
                    </SortHeader>
                  ))}
                </tr>
              </thead>
              <tbody>
                {rows.map((row) => (
                  <tr key={row.collection} className="border-b border-glass-border/60">
                    <th scope="row" className="py-2 pr-4 font-medium">
                      {row.collection}
                      {row.answering ? null : (
                        <span className="ml-2 text-xs font-normal text-muted-foreground">
                          (not answering)
                        </span>
                      )}
                    </th>
                    {columns.map((column) => {
                      const figure = column.value(row.counts);
                      return (
                        <td key={column.label} className="py-2 pr-4 text-right tabular-nums">
                          {figure.status === 'ready' && figure.value !== null
                            ? number.format(figure.value)
                            : '–'}
                        </td>
                      );
                    })}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : null}
      </div>
    </GlassCard>
  );
}

function asOfNote(figure: InventoryFigure): string {
  return figure.asOf === null ? '' : `as of ${durationSince(figure.asOf)} ago`;
}

function readyNote(figure: InventoryFigure, words: (value: number) => string): string | undefined {
  return figure.status === 'ready' && figure.value !== null ? words(figure.value) : undefined;
}

/** Two figures added: ready when both are, else the first one that is not. */
function sum(first: InventoryFigure, second: InventoryFigure): InventoryFigure {
  if (first.status !== 'ready') {
    return first;
  }
  if (second.status !== 'ready') {
    return second;
  }
  return { ...first, value: (first.value ?? 0) + (second.value ?? 0) };
}
