import { KeyRound } from 'lucide-react';

import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import type { ConnectionProfile } from '@/features/connections/api';

type ConnectionCardProps = {
  profile: ConnectionProfile;
  onEdit: () => void;
  onDelete: () => void;
};

/** One connection in the Settings list. Shows whether a token is saved, never the token. */
export function ConnectionCard({ profile, onEdit, onDelete }: ConnectionCardProps) {
  return (
    <GlassCard>
      <article className="flex flex-col gap-4 p-6 md:flex-row md:items-start md:justify-between">
        <div className="min-w-0">
          <h2 className="text-lg font-semibold">{profile.name}</h2>
          <p className="mt-1 truncate text-sm text-muted-foreground">{profile.baseUrl}</p>
          <dl className="mt-3 grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
            <dt className="text-muted-foreground">Kind</dt>
            <dd>{profile.kind === 'Server' ? 'Azure DevOps Server' : 'Azure DevOps Services'}</dd>
            <dt className="text-muted-foreground">Collections</dt>
            <dd>{profile.collections.join(', ')}</dd>
            <dt className="text-muted-foreground">Authentication</dt>
            <dd className="flex items-center gap-2">
              {profile.authMode === 'Pat' ? 'Personal access token' : 'Windows integrated'}
              {profile.hasSecret ? (
                <span className="inline-flex items-center gap-1 rounded-full border border-success/50 px-2 py-0.5 text-xs text-success">
                  <KeyRound aria-hidden="true" className="size-3" />
                  Token saved
                </span>
              ) : null}
            </dd>
          </dl>
        </div>
        <div className="flex shrink-0 gap-2">
          <Button variant="outline" size="sm" onClick={onEdit} aria-label={`Edit ${profile.name}`}>
            Edit
          </Button>
          <Button variant="ghost" size="sm" onClick={onDelete} aria-label={`Delete ${profile.name}`}>
            Delete
          </Button>
        </div>
      </article>
    </GlassCard>
  );
}
