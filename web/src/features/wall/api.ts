import { useQuery } from '@tanstack/react-query';
import { useEffect, useState } from 'react';
import { z } from 'zod';

import { collectionFreshnessSchema } from '@/features/ops/api';
import { apiRequest } from '@/lib/api-client';

// The wall's figures for today and the last hour (F-086).

export const wallTodaySchema = z.object({
  connectionId: z.uuid(),
  since: z.string(),
  freshness: z.array(collectionFreshnessSchema),
  activeUsersLastHour: z.number().nullable(),
  activeUsersToday: z.number().nullable(),
  productionDeploymentsToday: z.number().nullable(),
  deploymentsAsOf: z.string().nullable(),
});

export type WallToday = z.infer<typeof wallTodaySchema>;

/** The viewer's local midnight today, as an ISO time; it moves on when the date changes. */
export function localMidnight(now: Date): string {
  return new Date(now.getFullYear(), now.getMonth(), now.getDate()).toISOString();
}

/** People active and production deployments since the viewer's midnight (GET /api/ops/wall/today), every minute. */
export function useWallToday(connectionId: string | undefined) {
  const since = useLocalMidnight();
  return useQuery({
    queryKey: ['ops', 'wall-today', connectionId, since],
    queryFn: ({ signal }) =>
      apiRequest(
        `/api/ops/wall/today?${new URLSearchParams({ connectionId: connectionId ?? '', since }).toString()}`,
        {
          schema: wallTodaySchema,
          signal,
        },
      ),
    enabled: connectionId !== undefined,
    refetchInterval: 60_000,
    staleTime: 30_000,
    placeholderData: (previous) => previous,
  });
}

/** The local midnight, checked every minute so the wall moves to the next day by itself. */
function useLocalMidnight(): string {
  const [since, setSince] = useState(() => localMidnight(new Date()));
  useEffect(() => {
    const timer = window.setInterval(() => {
      setSince(localMidnight(new Date()));
    }, 60_000);
    return () => {
      window.clearInterval(timer);
    };
  }, []);
  return since;
}
