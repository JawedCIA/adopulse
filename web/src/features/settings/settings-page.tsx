import { Plug } from 'lucide-react';
import { Fragment, useState } from 'react';

import { PageHeader } from '@/app/page-header';
import { EmptyState } from '@/components/empty-state';
import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import { isAdmin, useCurrentUser } from '@/features/auth/current-user';
import { useCollectorStatus } from '@/features/collector/api';
import { useConnectionProfiles, type ConnectionProfile } from '@/features/connections/api';

import { ConnectionCard, type CollectionState } from './connection-card';
import { ConnectionForm } from './connection-form';
import { InventorySettings } from './inventory-settings';
import { DeleteConfirmation } from './delete-confirmation';

/** Settings: Admins manage Azure DevOps connections; everyone else sees why they cannot. */
export function SettingsPage() {
  const user = useCurrentUser();
  const admin = isAdmin(user.data);
  const profiles = useConnectionProfiles(admin);
  const collector = useCollectorStatus(admin);
  const collectionFor = (profileId: string): CollectionState =>
    collector.isPending
      ? { kind: 'loading' }
      : collector.isError
        ? { kind: 'error' }
        : { kind: 'data', statuses: collector.data.filter((status) => status.profileId === profileId) };
  const [editing, setEditing] = useState<ConnectionProfile | 'new' | null>(null);
  const [deleting, setDeleting] = useState<ConnectionProfile | null>(null);
  // The connection saved last: its card runs Test connection once when it appears.
  const [justSaved, setJustSaved] = useState<string | null>(null);
  const finishEditing = (saved?: ConnectionProfile) => {
    setEditing(null);
    if (saved !== undefined) {
      setJustSaved(saved.id);
    }
  };

  return (
    <div className="mx-auto max-w-5xl">
      <PageHeader title="Settings" summary="Connections to Azure DevOps Server or Services." />
      <div className="mb-6 flex items-center justify-between gap-4">
        <p className="text-sm text-muted-foreground">
          AdoPulse reads from these connections; tokens are stored encrypted.
        </p>
        {admin ? (
          <Button
            onClick={() => {
              setDeleting(null);
              setEditing('new');
            }}
          >
            Add connection
          </Button>
        ) : null}
      </div>

      {editing === 'new' ? <ConnectionForm key="new" className="mb-6" onDone={finishEditing} /> : null}

      {renderBody()}

      {admin ? (
        <div className="mt-8">
          <InventorySettings />
        </div>
      ) : null}
    </div>
  );

  function renderBody() {
    if (user.isPending || (admin && profiles.isPending)) {
      return <LoadingList />;
    }
    if (user.isError) {
      return <ErrorCard message="Your account could not be loaded." onRetry={() => void user.refetch()} />;
    }
    if (!admin) {
      return (
        <GlassCard>
          <p className="p-6 text-sm">Only administrators can manage connections.</p>
        </GlassCard>
      );
    }
    if (profiles.isError) {
      return <ErrorCard message="Connections could not be loaded." onRetry={() => void profiles.refetch()} />;
    }
    const list = profiles.data ?? [];
    if (list.length === 0) {
      return (
        <EmptyState icon={Plug} title="No connections yet">
          <p>Add a connection to Azure DevOps Server or Services to start collecting data.</p>
        </EmptyState>
      );
    }
    return (
      <div className="flex flex-col gap-4">
        {list.map((profile) =>
          // Edit and delete open where the user clicked: the form replaces the card, and the
          // confirmation sits right below it.
          editing !== null && editing !== 'new' && editing.id === profile.id ? (
            <ConnectionForm key={profile.id} profile={editing} onDone={finishEditing} />
          ) : (
            <Fragment key={profile.id}>
              <ConnectionCard
                profile={profile}
                autoTest={justSaved === profile.id}
                collection={collectionFor(profile.id)}
                onEdit={() => {
                  setDeleting(null);
                  setEditing(profile);
                }}
                onDelete={() => {
                  setEditing(null);
                  setDeleting(profile);
                }}
              />
              {deleting?.id === profile.id ? (
                <DeleteConfirmation
                  profile={deleting}
                  onDone={() => {
                    setDeleting(null);
                  }}
                />
              ) : null}
            </Fragment>
          ),
        )}
      </div>
    );
  }
}

function LoadingList() {
  return (
    <div role="status" aria-label="Loading connections" aria-busy="true" className="flex flex-col gap-4">
      <span className="sr-only">Loading connections…</span>
      {[0, 1].map((index) => (
        <GlassCard key={index}>
          <div className="flex flex-col gap-3 p-6">
            <div className="h-5 w-40 animate-pulse rounded bg-glass-border" />
            <div className="h-4 w-64 animate-pulse rounded bg-glass-border" />
          </div>
        </GlassCard>
      ))}
    </div>
  );
}

function ErrorCard({ message, onRetry }: { message: string; onRetry: () => void }) {
  return (
    <GlassCard>
      <div role="alert" className="flex flex-col items-start gap-4 p-6">
        <p className="text-sm">{message} Check that the AdoPulse API is running, then try again.</p>
        <Button variant="outline" onClick={onRetry}>
          Try again
        </Button>
      </div>
    </GlassCard>
  );
}
