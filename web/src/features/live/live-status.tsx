import { CircleDashed, CircleHelp, Clock, LoaderCircle, OctagonX, Radio } from 'lucide-react';
import { useId, useState, type ComponentType } from 'react';

import { durationSince, humanize } from '@/features/agents/format';
import {
  collectionLabel,
  compareCollections,
  useCollectorStatus,
  type CollectorJobStatus,
} from '@/features/collector/api';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { cn } from '@/lib/utils';

import { useLiveUpdates, type LiveState } from './live-updates';

/**
 * The header's one status for the chosen connection (F-034, which folds in F-026's live indicator), most important
 * first: the collector status unknown or still loading, nothing collected, a job failing, a job late, the live
 * connection still starting or down, and only then Live.
 */
export type HeaderState =
  'checking' | 'unknown' | 'notCollected' | 'failing' | 'late' | 'reconnecting' | 'live';

export function headerStateOf({
  jobs,
  error,
  live,
}: {
  jobs: readonly Pick<CollectorJobStatus, 'state'>[] | undefined;
  error: boolean;
  live: LiveState;
}): HeaderState {
  if (error) {
    return 'unknown';
  }
  if (jobs === undefined) {
    return 'checking';
  }
  if (jobs.every((job) => job.state === 'never')) {
    return 'notCollected';
  }
  if (jobs.some((job) => job.state === 'failing')) {
    return 'failing';
  }
  if (jobs.some((job) => job.state === 'late')) {
    return 'late';
  }
  if (live === 'connecting') {
    return 'checking';
  }
  return live === 'live' ? 'live' : 'reconnecting';
}

const views: Record<
  HeaderState,
  { word: string; detail: string; icon: ComponentType<{ className?: string }>; tone: string; motion?: string }
> = {
  checking: {
    word: 'Checking…',
    detail: 'Checking collection and the live connection.',
    icon: LoaderCircle,
    tone: 'border-glass-border text-muted-foreground',
    motion: 'motion-safe:animate-spin',
  },
  unknown: {
    word: 'Status unknown',
    detail: 'The collector status could not be loaded, so how fresh the data is is unknown.',
    icon: CircleHelp,
    tone: 'border-glass-border text-muted-foreground',
  },
  notCollected: {
    word: 'Not collected yet',
    detail: 'Nothing has been collected for this connection yet.',
    icon: CircleDashed,
    tone: 'border-glass-border text-muted-foreground',
  },
  failing: {
    word: 'Failing',
    detail: 'A collector job is failing, so some data is getting old.',
    icon: OctagonX,
    tone: 'border-failure/50 text-failure',
    motion: 'motion-safe:animate-pulse',
  },
  late: {
    word: 'Late',
    detail: 'A collector job is late, so some data is older than it should be.',
    icon: Clock,
    tone: 'border-warning/60 text-warning',
  },
  reconnecting: {
    word: 'Reconnecting…',
    detail:
      'Collection is on time, but the live connection is down; pages still refresh on their own timers.',
    icon: LoaderCircle,
    tone: 'border-glass-border text-muted-foreground',
    motion: 'motion-safe:animate-spin',
  },
  live: {
    word: 'Live',
    detail: 'Every collector job is on time and pages update as soon as new data is collected.',
    icon: Radio,
    tone: 'border-success/40 text-success',
  },
};

const liveWords: Record<LiveState, string> = {
  connecting: 'connecting',
  live: 'connected',
  reconnecting: 'reconnecting',
  polling: 'not connected; pages refresh on their own timers',
};

const jobNames: Record<string, string> = {
  agents: 'Agents',
  queue: 'Queue',
  builds: 'Pipeline runs',
  tests: 'Tests',
  pullRequests: 'Pull requests',
  workItems: 'Work items',
  attachments: 'Attachments',
  usage: 'Usage',
  platform: 'Platform health',
  environments: 'Environments',
  inventory: 'Inventory',
  taskUsage: 'Task usage',
  activeDeployments: 'Deployments in progress',
};

const jobStateWords: Record<CollectorJobStatus['state'], string> = {
  ok: 'OK',
  late: 'Late',
  failing: 'Failing',
  never: 'Not collected yet',
  skipped: 'Skipped, the previous run was still going',
};

/** The header status (F-034): follows the chosen connection; hidden while there is none. */
export function LiveStatus() {
  const { current } = useSelectedConnection();
  const live = useLiveUpdates(current?.id);
  const status = useCollectorStatus(current !== undefined);
  if (current === undefined) {
    return null;
  }
  const jobs = status.isSuccess ? status.data.filter((row) => row.profileId === current.id) : undefined;
  return (
    <LiveStatusView
      state={headerStateOf({ jobs, error: status.isError, live })}
      live={live}
      jobs={jobs ?? []}
    />
  );
}

/**
 * The status pill: always an icon and a word, never color alone; it moves only when motion is allowed. Hovering,
 * focusing, or pressing it shows each job and collection with its state and last collection time; Escape hides it.
 * A server-wide job (agents, queue; F-081) reads as "All collections" and comes first.
 * The details exist only while shown, so their words never double the pill's for search or assistive technology.
 * The pill sits in a live region, so a change of status is announced once.
 */
export function LiveStatusView({
  state,
  live = state === 'live' ? 'live' : 'polling',
  jobs = [],
}: {
  state: HeaderState;
  live?: LiveState;
  jobs?: readonly CollectorJobStatus[];
}) {
  const [open, setOpen] = useState(false);
  const tipId = useId();
  const view = views[state];
  const Icon = view.icon;
  const rows = [...jobs].sort(
    (a, b) => compareCollections(a.collection, b.collection) || jobName(a.job).localeCompare(jobName(b.job)),
  );
  const show = () => {
    setOpen(true);
  };
  const hide = () => {
    setOpen(false);
  };
  return (
    <div className="relative">
      <div role="status">
        <button
          type="button"
          data-state={state}
          aria-describedby={open ? tipId : undefined}
          onMouseEnter={show}
          onMouseLeave={hide}
          onFocus={show}
          onBlur={hide}
          onClick={() => {
            setOpen((current) => !current);
          }}
          onKeyDown={(event) => {
            if (event.key === 'Escape') {
              hide();
            }
          }}
          className={cn(
            'inline-flex items-center gap-2 rounded-full border px-3 py-1 text-xs font-medium whitespace-nowrap hover:bg-glass',
            view.tone,
          )}
        >
          {state === 'live' ? (
            <span aria-hidden="true" className="relative inline-flex size-3.5 items-center justify-center">
              <span className="absolute inline-flex size-2.5 rounded-full bg-success opacity-60 motion-safe:animate-ping" />
              <Radio className="relative size-3.5" />
            </span>
          ) : (
            <Icon aria-hidden="true" className={cn('size-3.5', view.motion)} />
          )}
          {view.word}
        </button>
      </div>
      {open ? (
        <div
          id={tipId}
          role="tooltip"
          className="absolute top-full right-0 z-50 mt-2 w-80 max-w-[calc(100vw-2rem)] rounded-xl border border-glass-border bg-[var(--app-sidebar-solid)] p-3 text-xs shadow-lg"
        >
          <p className="font-medium">{view.detail}</p>
          <p className="mt-1 text-muted-foreground">{`Live updates: ${liveWords[live]}.`}</p>
          {rows.length === 0 ? null : (
            <ul className="mt-2 flex flex-col gap-1 border-t border-glass-border pt-2">
              {rows.map((row) => (
                <li key={`${row.collection ?? ''}/${row.job}`} className="flex justify-between gap-3">
                  <span className="min-w-0 truncate">{`${collectionLabel(row.collection)} · ${jobName(row.job)}`}</span>
                  <span className={cn('shrink-0', rowTone(row.state))}>
                    {`${jobStateWords[row.state]}${row.lastFinishedAt === null ? '' : ` · ${durationSince(row.lastFinishedAt)} ago`}`}
                  </span>
                </li>
              ))}
            </ul>
          )}
        </div>
      ) : null}
    </div>
  );
}

function jobName(job: string): string {
  return jobNames[job] ?? humanize(job);
}

function rowTone(state: CollectorJobStatus['state']): string {
  if (state === 'failing') {
    return 'text-failure';
  }
  return state === 'late' ? 'text-warning' : 'text-muted-foreground';
}
