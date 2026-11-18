import {
  Ban,
  CircleCheck,
  CircleDashed,
  CircleMinus,
  CircleX,
  LoaderCircle,
  TriangleAlert,
  type LucideIcon,
} from 'lucide-react';

import { humanize } from '@/features/agents/format';
import { cn } from '@/lib/utils';

import type { PipelineStage } from './api';

/** How a stage looks: its word, icon, color, and (for live states) its motion, which stops under reduced motion. */
type StageLook = { label: string; icon: LucideIcon; tone: string; motion?: string };

/** A stage's state as an icon and a word (never color alone): TimelineRecordState, then TaskResult. */
export function stageLook(stage: PipelineStage): StageLook {
  if (stage.state === 'pending') {
    return { label: 'Pending', icon: CircleDashed, tone: 'text-muted-foreground' };
  }
  if (stage.state === 'inProgress') {
    return { label: 'Running', icon: LoaderCircle, tone: 'text-accent', motion: 'motion-safe:animate-spin' };
  }
  switch (stage.result) {
    case 'succeeded':
      return { label: 'Succeeded', icon: CircleCheck, tone: 'text-success' };
    case 'succeededWithIssues':
      return { label: 'Succeeded with issues', icon: TriangleAlert, tone: 'text-warning' };
    case 'failed':
      return { label: 'Failed', icon: CircleX, tone: 'text-failure' };
    case 'canceled':
      return { label: 'Canceled', icon: Ban, tone: 'text-muted-foreground' };
    case 'skipped':
      return { label: 'Skipped', icon: CircleMinus, tone: 'text-muted-foreground' };
    case 'abandoned':
      return { label: 'Abandoned', icon: CircleX, tone: 'text-warning' };
    default:
      return {
        label: humanize(stage.result ?? stage.state),
        icon: CircleDashed,
        tone: 'text-muted-foreground',
      };
  }
}

/** The run's stages in order, each with its state in text and an icon. */
export function StageStrip({ stages, label }: { stages: PipelineStage[]; label: string }) {
  if (stages.length === 0) {
    return <p className="text-sm text-muted-foreground">No stages reported yet.</p>;
  }
  return (
    <ol aria-label={label} className="flex flex-wrap items-stretch gap-2">
      {stages.map((stage) => {
        const look = stageLook(stage);
        const Icon = look.icon;
        return (
          <li
            key={`${String(stage.order)}-${stage.name}`}
            className="flex min-w-28 flex-1 items-center gap-2 rounded-lg border border-glass-border px-3 py-2"
          >
            <Icon aria-hidden="true" className={cn('size-4 shrink-0', look.tone, look.motion)} />
            <span className="flex flex-col leading-tight">
              <span className="text-sm font-medium">{stage.name}</span>
              <span className={cn('text-xs', look.tone)}>{look.label}</span>
            </span>
          </li>
        );
      })}
    </ol>
  );
}

/** The stages as a row of small icons, for the table; each icon's stage and state are in text for screen readers and as a tooltip. */
export function StagePips({ stages }: { stages: PipelineStage[] }) {
  if (stages.length === 0) {
    return <span className="text-xs text-muted-foreground">—</span>;
  }
  return (
    <ol className="flex flex-wrap items-center gap-1">
      {stages.map((stage) => {
        const look = stageLook(stage);
        const Icon = look.icon;
        const text = `${stage.name}: ${look.label}`;
        return (
          <li key={`${String(stage.order)}-${stage.name}`} title={text} className="flex">
            <Icon aria-hidden="true" className={cn('size-4', look.tone, look.motion)} />
            <span className="sr-only">{text}</span>
          </li>
        );
      })}
    </ol>
  );
}
