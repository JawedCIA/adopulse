import { KeyRound, PlugZap } from 'lucide-react';
import { useEffect, useRef } from 'react';

import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import { useTestConnection, type ConnectionProfile, type ProbeAreaStatus } from '@/features/connections/api';
import { cn } from '@/lib/utils';

type ConnectionCardProps = {
  profile: ConnectionProfile;
  onEdit: () => void;
  onDelete: () => void;
  /** Run Test connection once when the card appears (right after the connection was saved). */
  autoTest?: boolean;
};

const areaNames: Record<string, string> = {
  core: 'Projects',
  distributedTask: 'Agents and pools',
};

const statusLabels: Record<ProbeAreaStatus['status'], string> = {
  available: 'Available',
  notPermitted: 'Not permitted',
  notAvailable: 'Not available',
};

function authLabel(profile: ConnectionProfile): string {
  switch (profile.authMode) {
    case 'Pat':
      return 'Personal access token';
    case 'WindowsCredentials':
      return `Windows account ${profile.username ?? ''}`.trim();
    case 'Integrated':
      return 'Windows integrated (the app’s own identity)';
  }
}

/**
 * One connection in the Settings list. Shows whether a secret is saved, never the secret, and what the
 * last Test connection found; Test connection runs the capability probe again.
 */
export function ConnectionCard({ profile, onEdit, onDelete, autoTest = false }: ConnectionCardProps) {
  const test = useTestConnection();
  const started = useRef(false);

  useEffect(() => {
    if (autoTest && !started.current) {
      started.current = true;
      test.mutate(profile.id);
    }
  }, [autoTest, profile.id, test]);

  return (
    <GlassCard>
      <article className="flex flex-col gap-4 p-6" aria-labelledby={`connection-${profile.id}`}>
        <div className="flex flex-col gap-4 md:flex-row md:items-start md:justify-between">
          <div className="min-w-0">
            <h2 id={`connection-${profile.id}`} className="text-lg font-semibold">
              {profile.name}
            </h2>
            <p className="mt-1 truncate text-sm text-muted-foreground">{profile.baseUrl}</p>
            <dl className="mt-3 grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
              <dt className="text-muted-foreground">Kind</dt>
              <dd>{profile.kind === 'Server' ? 'Azure DevOps Server' : 'Azure DevOps Services'}</dd>
              <dt className="text-muted-foreground">Collections</dt>
              <dd>{profile.collections.join(', ')}</dd>
              <dt className="text-muted-foreground">Authentication</dt>
              <dd className="flex items-center gap-2">
                {authLabel(profile)}
                {profile.hasSecret ? (
                  <span className="inline-flex items-center gap-1 rounded-full border border-success/50 px-2 py-0.5 text-xs text-success">
                    <KeyRound aria-hidden="true" className="size-3" />
                    {profile.authMode === 'WindowsCredentials' ? 'Password saved' : 'Token saved'}
                  </span>
                ) : null}
              </dd>
            </dl>
          </div>
          <div className="flex shrink-0 flex-wrap gap-2">
            <Button
              variant="outline"
              size="sm"
              disabled={test.isPending}
              onClick={() => {
                test.mutate(profile.id);
              }}
              aria-label={`${test.isPending ? 'Testing' : 'Test'} connection to ${profile.name}`}
            >
              <PlugZap aria-hidden="true" />
              {test.isPending ? 'Testing…' : 'Test connection'}
            </Button>
            <Button variant="outline" size="sm" onClick={onEdit} aria-label={`Edit ${profile.name}`}>
              Edit
            </Button>
            <Button variant="ghost" size="sm" onClick={onDelete} aria-label={`Delete ${profile.name}`}>
              Delete
            </Button>
          </div>
        </div>
        <TestStatus profile={profile} test={test} />
      </article>
    </GlassCard>
  );
}

function TestStatus({
  profile,
  test,
}: {
  profile: ConnectionProfile;
  test: ReturnType<typeof useTestConnection>;
}) {
  if (test.isError) {
    return (
      <p role="alert" className="rounded-lg border border-failure/50 px-4 py-3 text-sm">
        The test could not run: {test.error.message}
      </p>
    );
  }
  if (test.data?.succeeded === false) {
    return (
      <p role="alert" className="rounded-lg border border-failure/50 px-4 py-3 text-sm">
        {test.data.summary}
      </p>
    );
  }
  if (profile.probedAt === null) {
    return <p className="text-sm text-muted-foreground">{test.isPending ? 'Testing…' : 'Not tested yet.'}</p>;
  }

  return (
    <div className="flex flex-col gap-2 border-t border-glass-border pt-4 text-sm">
      <p>
        <span className="text-muted-foreground">
          Last tested <time dateTime={profile.probedAt}>{new Date(profile.probedAt).toLocaleString()}</time>:
        </span>{' '}
        {profile.probeSummary}
      </p>
      {profile.probeAreas.length > 0 ? (
        <ul className="flex flex-wrap gap-2">
          {profile.probeAreas.map((area) => (
            <li
              key={area.area}
              className={cn(
                'inline-flex items-center gap-2 rounded-full border px-3 py-1 text-xs',
                area.status === 'available' ? 'border-success/50' : 'border-warning/50',
              )}
            >
              <span>{areaNames[area.area] ?? area.area}</span>
              <span className={area.status === 'available' ? 'text-success' : 'text-warning'}>
                {statusLabels[area.status]}
              </span>
            </li>
          ))}
        </ul>
      ) : null}
    </div>
  );
}
