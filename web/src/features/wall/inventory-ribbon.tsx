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
    { icon: Workflow, label: 'Pipeline runs, 30 d', figure: totals.pipelineRuns30d },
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
      className="rounded-2xl border border-glass-border bg-glass px-[2vh] py-[0.6vh]"
    >
      <dl className="grid grid-cols-[repeat(auto-fit,minmax(11vh,1fr))] gap-x-[1.5vh] gap-y-[0.6vh]">
        {ribbonItems(data).map(({ icon: Icon, label, figure }) => {
          const ready = figure.status === 'ready' && figure.value !== null;
          return (
            <div key={label} className="flex min-w-0 flex-col">
              <dt
                className="flex min-w-0 items-center gap-1 text-muted-foreground"
                style={{ fontSize: wallType.small }}
              >
                <Icon aria-hidden="true" className="size-[1em] shrink-0" />
                <span className="truncate">{label}</span>
              </dt>
              <dd
                className="font-bold leading-tight tabular-nums"
                style={{ fontSize: wallType.ribbon }}
                title={figure.status === 'ready' ? undefined : notReady[figure.status]}
              >
                {ready ? number.format(figure.value ?? 0) : '–'}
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
