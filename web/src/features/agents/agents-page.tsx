import { Server } from 'lucide-react';
import { useState } from 'react';
import { Link } from 'react-router';

import { PageHeader } from '@/app/page-header';
import { EmptyState } from '@/components/empty-state';
import { GlassCard } from '@/components/ui/glass-card';
import { isAdmin, useCurrentUser } from '@/features/auth/current-user';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { usePoolAgents, usePools, type PoolsResponse } from '@/features/ops/api';
import { ErrorPanel, Loading, StaleBanner } from '@/features/ops/board-states';

import { AgentTable } from './agent-table';
import { PoolCards, poolKey } from './pool-cards';

const title = 'Agents';
const summary = 'Agent health across every pool.';

/**
 * The agents board (F-030) for the connection chosen in the header: a card per pool and the chosen
 * pool's agents. Refreshes every 15 seconds; a banner warns when the collector is late or failing.
 */
export function AgentsPage() {
  const user = useCurrentUser();
  const { connections, current } = useSelectedConnection();
  const pools = usePools(current?.id);

  return (
    <div className="mx-auto max-w-6xl">
      <PageHeader title={title} summary={summary} />
      {render()}
    </div>
  );

  function render() {
    if (connections.isPending) {
      return <Loading label="Loading agents" />;
    }
    if (connections.isError) {
      return (
        <ErrorPanel message="Connections could not be loaded." onRetry={() => void connections.refetch()} />
      );
    }
    if (current === undefined) {
      return (
        <EmptyState icon={Server} title="No Azure DevOps connection yet">
          {isAdmin(user.data) ? (
            <p>
              Agents appear here once a connection is added.{' '}
              <Link to="/settings" className="font-medium text-accent underline-offset-4 hover:underline">
                Add a connection in Settings
              </Link>
            </p>
          ) : (
            <p>Ask an administrator to add a connection to Azure DevOps.</p>
          )}
        </EmptyState>
      );
    }
    if (pools.isPending) {
      return <Loading label="Loading agents" />;
    }
    if (pools.isError) {
      return <ErrorPanel message="Agents could not be loaded." onRetry={() => void pools.refetch()} />;
    }
    return <Board connectionId={current.id} data={pools.data} />;
  }
}

function Board({ connectionId, data }: { connectionId: string; data: PoolsResponse }) {
  const [chosen, setChosen] = useState<string | undefined>();
  const selectedPool = data.pools.find((pool) => poolKey(pool) === chosen) ?? data.pools[0];
  const collections = data.freshness.map((freshness) => freshness.collection);
  const neverCollected = data.freshness.every((freshness) => freshness.asOf === null);

  return (
    <div className="flex flex-col gap-6">
      <StaleBanner freshness={data.freshness} />
      {data.pools.length === 0 ? (
        neverCollected ? (
          <EmptyState icon={Server} title="Not collected yet">
            <p>
              The collector gathers this connection&apos;s agents every 30 seconds. They appear here after its
              first run.
            </p>
          </EmptyState>
        ) : (
          <EmptyState icon={Server} title="No agent pools">
            <p>This connection has no agent pools.</p>
          </EmptyState>
        )
      ) : (
        <>
          <PoolCards
            pools={data.pools}
            collections={collections}
            selected={selectedPool === undefined ? undefined : poolKey(selectedPool)}
            onSelect={setChosen}
          />
          {selectedPool === undefined ? null : (
            <PoolAgents
              // A fresh table per pool: never reuse one table across pools' lists.
              key={poolKey(selectedPool)}
              connectionId={connectionId}
              collection={selectedPool.collection}
              poolId={selectedPool.poolId}
              poolName={selectedPool.poolName}
            />
          )}
        </>
      )}
    </div>
  );
}

function PoolAgents({
  connectionId,
  collection,
  poolId,
  poolName,
}: {
  connectionId: string;
  collection: string;
  poolId: number;
  poolName: string;
}) {
  const agents = usePoolAgents(connectionId, poolId, collection);
  return (
    <GlassCard>
      <section aria-labelledby={`pool-${String(poolId)}-agents`} className="flex flex-col gap-4 p-6">
        <h2 id={`pool-${String(poolId)}-agents`} className="text-lg font-semibold">{`${poolName} agents`}</h2>
        {agents.isPending ? (
          <Loading label={`Loading ${poolName} agents`} plain />
        ) : agents.isError ? (
          <ErrorPanel
            message="This pool's agents could not be loaded."
            onRetry={() => void agents.refetch()}
            plain
          />
        ) : agents.data.agents.length === 0 ? (
          <p className="text-sm text-muted-foreground">No agents in this pool.</p>
        ) : (
          <AgentTable
            poolName={poolName}
            agents={agents.data.agents}
            baselineVersion={agents.data.baselineVersion}
          />
        )}
      </section>
    </GlassCard>
  );
}
