import {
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

import type { InventoryFigure, InventoryResponse } from '@/features/overview/api';

import { wallType } from './wall-layout';

const number = new Intl.NumberFormat('en');
const oneDecimal = new Intl.NumberFormat('en', { maximumFractionDigits: 1 });

/**
 * A count as the ribbon shows it (F-096): in full below 100,000, otherwise short ("392 k", "1.2 M") so a figure never
 * runs into its neighbour. `full` is always the whole number, for the accessible name and the tooltip.
 */
export function ribbonNumber(value: number): { text: string; full: string } {
  const full = number.format(value);
  if (value >= 1_000_000) {
    return { text: `${oneDecimal.format(value / 1_000_000)} M`, full };
  }
  if (value >= 100_000) {
    return { text: `${String(Math.round(value / 1000))} k`, full };
  }
  return { text: full, full };
}

type RibbonItem = { icon: LucideIcon; label: string; figure: InventoryFigure };

/** Two figures added: ready when both are, else the first one that is not (as the Overview adds them). */
function sum(first: InventoryFigure, second: InventoryFigure): InventoryFigure {
  if (first.status !== 'ready') {
    return first;
  }
  if (second.status !== 'ready') {
    return second;
  }
  return { ...first, value: (first.value ?? 0) + (second.value ?? 0) };
}

/** The Overview's twelve inventory figures (F-076), in its order, with short labels for the wall. */
export function ribbonItems(data: InventoryResponse): RibbonItem[] {
  const { totals } = data;
  return [
    {
      icon: Database,
      label: 'Collections',
      figure: { status: 'ready', asOf: null, value: data.collections, since: null },
    },
    { icon: Layers, label: 'Team projects', figure: totals.teamProjects },
    { icon: Server, label: 'Agents', figure: totals.agents },
    { icon: Workflow, label: 'Pipelines', figure: sum(totals.buildPipelines, totals.releasePipelines) },
    { icon: FolderGit2, label: 'Repositories', figure: totals.repositories },
    { icon: ClipboardList, label: 'Work items', figure: totals.workItems },
    { icon: TestTubeDiagonal, label: 'Test cases', figure: totals.testCases },
    { icon: Workflow, label: 'Runs, 30 d', figure: totals.pipelineRuns30d },
    { icon: GitMerge, label: 'PRs merged, 30 d', figure: totals.pullRequestsMerged30d },
    { icon: FlaskConical, label: 'Test runs, 30 d', figure: totals.testRuns30d },
    { icon: Users, label: 'Active users, 30 d', figure: totals.activeUsers30d },
    { icon: Rocket, label: 'Deployments, 30 d', figure: totals.deployments30d },
  ];
}

const notReady: Record<Exclude<InventoryFigure['status'], 'ready'>, string> = {
  notCollected: 'not collected yet',
  notPermitted: 'not permitted for this account',
  notAvailable: 'not available',
};

/**
 * The platform's size on one thin row (F-086): the Overview's inventory, numbers and short labels only, quieter
 * than the live figures since it changes over hours. A figure not collected shows a dash, never a zero.
 */
export function InventoryRibbon({ data }: { data: InventoryResponse | undefined }) {
  if (data === undefined) {
    return null;
  }
  return (
    <section
      aria-label="Platform inventory"
      className="rounded-2xl border border-glass-border bg-glass px-[calc(2*var(--wu))] py-[calc(0.6*var(--wu))]"
    >
      <dl className="grid grid-cols-[repeat(auto-fit,minmax(calc(11*var(--wu)),1fr))] gap-x-[calc(2*var(--wu))] gap-y-[calc(0.6*var(--wu))]">
        {ribbonItems(data).map(({ icon: Icon, label, figure }) => {
          const ready = figure.status === 'ready' && figure.value !== null;
          const count = ready ? ribbonNumber(figure.value ?? 0) : null;
          return (
            <div key={label} className="flex min-w-0 flex-col">
              <dt
                className="flex min-w-0 items-start gap-1 leading-tight text-muted-foreground"
                style={{ fontSize: wallType.small }}
              >
                <Icon aria-hidden="true" className="mt-[0.1em] size-[1em] shrink-0" />
                {/* Labels wrap onto a second line rather than being cut off. */}
                <span className="min-w-0 break-words">{label}</span>
              </dt>
              <dd
                className="whitespace-nowrap font-bold leading-tight tabular-nums"
                style={{ fontSize: wallType.ribbon }}
                title={figure.status === 'ready' ? count?.full : notReady[figure.status]}
              >
                {count === null && '–'}
                {count !== null && count.text === count.full && count.text}
                {count !== null && count.text !== count.full && (
                  <>
                    <span aria-hidden="true">{count.text}</span>
                    <span className="sr-only">{count.full}</span>
                  </>
                )}
                {!ready && figure.status !== 'ready' && (
                  <span className="sr-only">{` (${notReady[figure.status]})`}</span>
                )}
              </dd>
            </div>
          );
        })}
      </dl>
    </section>
  );
}
