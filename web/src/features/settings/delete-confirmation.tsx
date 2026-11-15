import { useEffect, useId, useRef } from 'react';

import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import { useDeleteConnection, type ConnectionProfile } from '@/features/connections/api';

type DeleteConfirmationProps = {
  profile: ConnectionProfile;
  onDone: () => void;
};

/** Asks before deleting a connection; focus moves to Cancel so Enter never deletes by accident. */
export function DeleteConfirmation({ profile, onDone }: DeleteConfirmationProps) {
  const titleId = useId();
  const textId = useId();
  const cancel = useRef<HTMLButtonElement>(null);
  const remove = useDeleteConnection();

  useEffect(() => {
    cancel.current?.focus();
  }, []);

  return (
    <GlassCard className="mb-6">
      <div
        role="alertdialog"
        aria-labelledby={titleId}
        aria-describedby={textId}
        className="flex flex-col gap-4 p-6"
      >
        <p id={titleId} className="text-lg font-semibold">
          Delete {profile.name}?
        </p>
        <p id={textId} className="text-sm text-muted-foreground">
          The connection and its saved token are removed. Data already collected stays until retention removes
          it.
        </p>
        {remove.isError ? (
          <p role="alert" className="text-sm text-failure">
            {remove.error.message}
          </p>
        ) : null}
        <div className="flex gap-3">
          <Button
            disabled={remove.isPending}
            onClick={() => {
              remove.mutate({ id: profile.id, version: profile.version }, { onSuccess: onDone });
            }}
          >
            Delete
          </Button>
          <Button ref={cancel} variant="ghost" onClick={onDone}>
            Cancel
          </Button>
        </div>
      </div>
    </GlassCard>
  );
}
