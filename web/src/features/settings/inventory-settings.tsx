import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { z } from 'zod';

import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import { ApiError, apiRequest } from '@/lib/api-client';

export const inventorySettingsSchema = z.object({ activeCommitThreshold: z.number(), version: z.string() });

const MIN = 1;
const MAX = 1000;

/**
 * Settings → Inventory (F-076, Admins): how many commits in 6 months make a team project active on the Overview.
 * Saved with the loaded version; another Admin's save in between is refused and said so.
 */
export function InventorySettings() {
  const client = useQueryClient();
  const settings = useQuery({
    queryKey: ['inventory-settings'],
    queryFn: ({ signal }) =>
      apiRequest('/api/admin/inventory/settings', { schema: inventorySettingsSchema, signal }),
  });
  const save = useMutation({
    mutationFn: (change: { version: string; activeCommitThreshold: number }) =>
      apiRequest('/api/admin/inventory/settings', {
        method: 'PUT',
        body: change,
        schema: inventorySettingsSchema,
      }),
    onSuccess: async () => {
      await client.invalidateQueries({ queryKey: ['inventory-settings'] });
      // The Overview's inventory reads the threshold.
      await client.invalidateQueries({ queryKey: ['overview'] });
    },
  });
  const [draft, setDraft] = useState<string | null>(null);

  return (
    <GlassCard>
      <section aria-labelledby="inventory-settings" className="flex flex-col gap-4 p-6">
        <div>
          <h2 id="inventory-settings" className="text-lg font-semibold">
            Inventory
          </h2>
          <p className="mt-1 text-sm text-muted-foreground">
            The Overview counts a team project as active when, in the last 6 months, it had a pipeline run, a
            work item change, or at least this many commits across its Git repositories. A higher number takes
            effect for projects active only through commits at the inventory&apos;s next daily pass.
          </p>
        </div>
        {settings.isPending ? (
          <p role="status" aria-busy="true" className="text-sm text-muted-foreground">
            Loading the inventory settings…
          </p>
        ) : settings.isError ? (
          <div role="alert" className="flex flex-col items-start gap-3 text-sm">
            <p>The inventory settings could not be loaded.</p>
            <Button variant="outline" onClick={() => void settings.refetch()}>
              Try again
            </Button>
          </div>
        ) : (
          <form
            className="flex flex-wrap items-end gap-3"
            onSubmit={(event) => {
              event.preventDefault();
              const value = Number(draft ?? settings.data.activeCommitThreshold);
              save.mutate(
                { version: settings.data.version, activeCommitThreshold: value },
                {
                  onSuccess: () => {
                    setDraft(null);
                  },
                },
              );
            }}
          >
            <label className="flex flex-col gap-1 text-sm">
              <span>Commits in 6 months that make a project active</span>
              <input
                type="number"
                inputMode="numeric"
                min={MIN}
                max={MAX}
                step={1}
                required
                value={draft ?? String(settings.data.activeCommitThreshold)}
                onChange={(event) => {
                  setDraft(event.target.value);
                  save.reset();
                }}
                aria-invalid={fieldError(save.error) !== undefined}
                aria-describedby={
                  fieldError(save.error) === undefined ? undefined : 'inventory-threshold-error'
                }
                className="h-9 w-32 rounded-md border border-control-border bg-surface px-2 text-sm"
              />
            </label>
            <Button type="submit" disabled={save.isPending}>
              {save.isPending ? 'Saving…' : 'Save'}
            </Button>
            {save.isSuccess ? (
              <p role="status" className="text-sm text-success">
                Saved.
              </p>
            ) : null}
            {save.isError ? (
              <p id="inventory-threshold-error" role="alert" className="w-full text-sm text-failure">
                {messageFor(save.error)}
              </p>
            ) : null}
          </form>
        )}
      </section>
    </GlassCard>
  );
}

function fieldError(error: unknown): string | undefined {
  return error instanceof ApiError ? error.fieldErrors.activeCommitThreshold?.[0] : undefined;
}

function messageFor(error: unknown): string {
  if (error instanceof ApiError && error.status === 409) {
    return 'Another administrator changed this setting after you loaded it. Reload the page and try again.';
  }
  return fieldError(error) ?? 'The setting could not be saved. Try again.';
}
