import { durationSince } from '@/features/agents/format';
import { jobName, type CollectorJobStatus } from '@/features/collector/api';
import type { CollectionFreshness } from '@/features/ops/api';

// The wall's Azure DevOps server band (F-086): one status anyone can read from across the room.

export type ServerInputs = {
  platform:
    | {
        status: 'up' | 'degraded' | 'down' | 'unknown';
        reasons: string[];
        lastContact: string | null;
        p95Ms: number | null;
      }
    | undefined;
  collections: number;
  collectionsAnswering: number;
  freshness: CollectionFreshness[];
  /** What makes the data stale, as `staleJobs` words it; the band names the first. */
  behind?: string[];
  now: number;
};

/** The jobs the wall's freshness follows (the Overview's rule): agents, the queue, and pipeline runs. */
const followedJobs = new Set(['agents', 'queue', 'builds']);

/**
 * The late or failing jobs behind the wall's data for one connection (F-096), failing first, worded for the band:
 * "Pipeline runs in Archive: late", or "Agents: failing" for a server-wide job.
 */
export function staleJobs(statuses: CollectorJobStatus[], connectionId: string): string[] {
  return statuses
    .filter(
      (status) =>
        status.profileId === connectionId &&
        followedJobs.has(status.job) &&
        (status.state === 'late' || status.state === 'failing'),
    )
    .sort(
      (a, b) =>
        (a.state === 'failing' ? 0 : 1) - (b.state === 'failing' ? 0 : 1) ||
        jobName(a.job).localeCompare(jobName(b.job)) ||
        (a.collection ?? '').localeCompare(b.collection ?? ''),
    )
    .map(
      (status) =>
        `${jobName(status.job)}${status.collection === null ? '' : ` in ${status.collection}`}: ${status.state}`,
    );
}

export type ServerStatus = {
  tone: 'healthy' | 'degraded' | 'down' | 'unknown';
  label: string;
  detail: string;
};

/** Older than this, the last contact no longer says anything about the server now. */
const staleAfterSeconds = 300;

/**
 * Down or degraded as the platform check says, degraded when a collection does not answer, and unknown (never
 * healthy) when the wall's data is old: the collector late or failing, or no contact for over 5 minutes.
 */
export function serverStatus({
  platform,
  collections,
  collectionsAnswering,
  freshness,
  behind = [],
  now,
}: ServerInputs): ServerStatus {
  if (platform === undefined || platform.lastContact === null) {
    return { tone: 'unknown', label: 'Not checked yet', detail: 'Waiting for the first check of the server' };
  }
  const heard = `Last heard from the server ${durationSince(platform.lastContact, now)} ago`;
  const collectorBehind = freshness.some(
    (entry) => entry.collectorState === 'late' || entry.collectorState === 'failing',
  );
  const contactOld = (now - new Date(platform.lastContact).getTime()) / 1000 > staleAfterSeconds;
  if (platform.status === 'down') {
    return { tone: 'down', label: 'Down', detail: platform.reasons[0] ?? heard };
  }
  if (collectorBehind && behind.length > 0) {
    const more = behind.length > 1 ? ` (and ${String(behind.length - 1)} more)` : '';
    return { tone: 'unknown', label: 'Data is stale', detail: `${behind[0] ?? ''}${more}. ${heard}` };
  }
  if (collectorBehind || contactOld) {
    return { tone: 'unknown', label: 'Data is stale', detail: heard };
  }
  if (platform.status === 'degraded') {
    return { tone: 'degraded', label: 'Degraded', detail: platform.reasons[0] ?? heard };
  }
  if (collectionsAnswering < collections) {
    return {
      tone: 'degraded',
      label: 'Degraded',
      detail: `${String(collectionsAnswering)} of ${String(collections)} collections answering`,
    };
  }
  return { tone: 'healthy', label: 'Healthy', detail: heard };
}
