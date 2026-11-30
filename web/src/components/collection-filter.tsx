import { Info, type LucideIcon } from 'lucide-react';
import type { ReactNode } from 'react';

import { EmptyState } from '@/components/empty-state';

import { useSelectedConnection } from '@/features/connections/selected-connection';
import { useSearchValue } from '@/lib/use-search-value';

/** A page's collection choice: '' is every collection. */
export type CollectionChoice = {
  /** The chosen collection, in the connection's own spelling, or '' for all collections. */
  collection: string;
  /** The connection's collections ([] while unknown). */
  collections: string[];
  /** A name from the address that this connection does not have (shown as all collections), or null. */
  unknown: string | null;
  /** Chooses a collection ('' for all); `others` change other address values in the same step. */
  choose: (collection: string, others?: Record<string, string>) => void;
};

/**
 * The page's Collection filter state (F-077), kept in that page's address as `?collection=` and never carried to
 * other pages. A name the chosen connection does not have falls back to all collections, and is reported so the
 * page can say so. Names match ignoring case and come back in the connection's spelling.
 */
export function useCollectionFilter(): CollectionChoice {
  const { current } = useSelectedConnection();
  const [value, setValue] = useSearchValue('collection');
  const collections = current?.collections ?? [];
  const match = collections.find((name) => name.toLowerCase() === value.toLowerCase());
  // Until the connection is known nothing is fetched, so nothing is judged unknown either.
  const unknown = value !== '' && current !== undefined && match === undefined ? value : null;
  return { collection: match ?? '', collections, unknown, choose: setValue };
}

/**
 * The Collection filter control: "All collections" and each of the connection's collections. With one collection
 * there is nothing to choose, so it shows nothing. When the address named an unknown collection, it says the page
 * shows all collections instead.
 */
export function CollectionFilter({
  filter,
  onChange,
  resets = [],
  allowAll = true,
}: {
  filter: CollectionChoice;
  /** Instead of the default (set the collection and clear `resets`), for pages that need more. */
  onChange?: (collection: string) => void;
  /** Address values cleared with a new collection, as they belong to one (project, definition, repository). */
  resets?: string[];
  /** False where a page needs exactly one collection (Access: permissions exist per collection). */
  allowAll?: boolean;
}) {
  const { collection, collections, unknown, choose } = filter;
  const change =
    onChange ??
    ((next: string) => {
      choose(next, Object.fromEntries(resets.map((name) => [name, ''])));
    });
  return (
    <>
      {collections.length > 1 ? (
        <label className="flex items-center gap-2 text-sm">
          <span>Collection</span>
          <select
            value={allowAll ? collection : collection || (collections[0] ?? '')}
            onChange={(event) => {
              change(event.target.value);
            }}
            className="h-9 rounded-md border border-control-border bg-surface px-2 text-sm"
          >
            {allowAll ? <option value="">All collections</option> : null}
            {collections.map((name) => (
              <option key={name} value={name}>
                {name}
              </option>
            ))}
          </select>
        </label>
      ) : null}
      {unknown === null ? null : (
        <p role="status" className="inline-flex items-center gap-1.5 text-xs text-muted-foreground">
          <Info aria-hidden="true" className="size-3.5 shrink-0" />
          {`This connection has no collection named “${unknown}”, so ${allowAll ? 'all collections are shown' : `${collections[0] ?? 'its first collection'} is shown`}.`}
        </p>
      )}
    </>
  );
}

/** The `collection=` value for an API call: undefined means every collection. */
export function collectionParam(filter: CollectionChoice): string | undefined {
  return filter.collection === '' ? undefined : filter.collection;
}

/**
 * Whether tables show a Collection column (F-077): when the connection has several collections and the page shows
 * them all. With one collection chosen, or only one to choose, every row would say the same.
 */
export function useShowCollectionColumn(): boolean {
  const { collection, collections } = useCollectionFilter();
  return collection === '' && collections.length > 1;
}

/** The not-collected title: naming the chosen collection, if any ("Nothing collected for Fabrikam yet"). */
export function notCollectedTitle(collection: string, verb: 'collected' | 'checked' = 'collected'): string {
  return collection === '' ? `Not ${verb} yet` : `Nothing ${verb} for ${collection} yet`;
}

/**
 * A page's empty state before its first collection (F-077): it names the collection chosen in the page's Collection
 * filter, so "nothing yet" is never mistaken for the whole server.
 */
export function NotCollected({
  icon,
  verb = 'collected',
  children,
}: {
  icon: LucideIcon;
  verb?: 'collected' | 'checked';
  children: ReactNode;
}) {
  const { collection } = useCollectionFilter();
  return (
    <EmptyState icon={icon} title={notCollectedTitle(collection, verb)}>
      {children}
    </EmptyState>
  );
}
