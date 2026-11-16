import { createContext, useContext, useMemo, useState, type ReactNode } from 'react';

import { readConnectionPreference, writeConnectionPreference } from '@/lib/preferences';

import { useConnectionSummaries, type ConnectionSummary } from './api';

type SelectedConnection = {
  /** The connections list query (loading, error, or data). */
  connections: ReturnType<typeof useConnectionSummaries>;
  /** The chosen connection: the remembered one if it still exists, otherwise the first. */
  current: ConnectionSummary | undefined;
  select: (connectionId: string) => void;
};

const SelectedConnectionContext = createContext<SelectedConnection | null>(null);

/**
 * Shares the connection chosen in the header selector with the pages that show its data. The choice
 * is remembered through preferences.ts.
 */
export function SelectedConnectionProvider({ children }: { children: ReactNode }) {
  const connections = useConnectionSummaries();
  const [remembered, setRemembered] = useState<string | null>(readConnectionPreference);
  const list = connections.data;

  const value = useMemo<SelectedConnection>(
    () => ({
      connections,
      current: list?.find((connection) => connection.id === remembered) ?? list?.[0],
      select: (connectionId) => {
        setRemembered(connectionId);
        writeConnectionPreference(connectionId);
      },
    }),
    [connections, list, remembered],
  );

  return <SelectedConnectionContext value={value}>{children}</SelectedConnectionContext>;
}

export function useSelectedConnection(): SelectedConnection {
  const value = useContext(SelectedConnectionContext);
  if (value === null) {
    throw new Error('useSelectedConnection must be used inside SelectedConnectionProvider.');
  }
  return value;
}
