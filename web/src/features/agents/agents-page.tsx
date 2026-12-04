import { Server, X } from 'lucide-react';
import { useMemo } from 'react';
import { Link } from 'react-router';

import { PageHeader } from '@/app/page-header';
import { EmptyState } from '@/components/empty-state';
import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import { isAdmin, useCurrentUser } from '@/features/auth/current-user';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { useAllAgents, usePools, type PoolsResponse } from '@/features/ops/api';
import {
  ErrorPanel,
  Loading,
  NotCollectedYet,
  ServerPoolsNote,
  StaleBanner,
} from '@/features/ops/board-states';
import { FreshnessNote } from '@/features/ops/freshness';
import { poolKey, usePoolChoice } from '@/features/ops/pool-choice';
import { PoolChips } from '@/features/ops/pool-chips';
import { useSearchValue } from '@/lib/use-search-value';

import { AgentTable } from './agent-table';
import { AgentLoadPanel, AgentSummary, AgentsOverTime } from './agents-history';
import { capacityOrder, capacityState, type CapacityState } from './capacity-options';
import { CapacityPanel } from './capacity-panel';

const title = 'Agents';
const summary = 'Agent health across every pool.';

/**
 * The agents board (F-030, F-084) for the connection chosen in the header, top to bottom: the whole server's
 * summary, the pool chips, the chosen pools' capacity beside their agents over time, load per agent, and the
 * agents. Refreshes every 15 seconds; a banner warns when the collector is late or failing.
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
  const neverCollected = data.freshness.every((freshness) => freshness.asOf === null);

  return (
    <div className="flex flex-col gap-6">
      <FreshnessNote freshness={data.freshness} />
      <ServerPoolsNote />
      <StaleBanner freshness={data.freshness} />
      {data.pools.length === 0 ? (
        neverCollected ? (
          <NotCollectedYet icon={Server}>
            <p>
              The collector gathers this connection&apos;s agents every 30 seconds. They appear here after its
              first run.
            </p>
          </NotCollectedYet>
        ) : (
          <EmptyState icon={Server} title="No agent pools">
            <p>This connection has no agent pools.</p>
          </EmptyState>
        )
      ) : (
        <>
          <AgentSummary pools={data.pools} freshness={data.freshness} />
          <PoolsView connectionId={connectionId} data={data} />
        </>
      )}
    </div>
  );
}

/** Pool chips, the chosen pools' capacity and history, and their agents (F-036, F-084). */
function PoolsView({ connectionId, data }: { connectionId: string; data: PoolsResponse }) {
  const { selected, pool, missing, choose } = usePoolChoice(data.pools);
  const all = useAllAgents(connectionId);
  const baselines = useMemo(
    () => Object.fromEntries(data.pools.map((candidate) => [poolKey(candidate), candidate.baselineVersion])),
    [data.pools],
  );
  const agents = useMemo(
    () => (all.data?.agents ?? []).filter((agent) => pool === undefined || poolKey(agent) === poolKey(pool)),
    [all.data, pool],
  );
  const chosenPools = pool === undefined ? data.pools : [pool];
  const scope = pool === undefined ? 'all pools' : pool.poolName;
  // The capacity state the table is filtered to (F-038), kept in the address; an unknown value is no filter.
  const [stateParam, setStateParam] = useSearchValue('state');
  const chosenState = capacityOrder.find((state) => state.key === stateParam);
  const shown = useMemo(
    () =>
      chosenState === undefined ? agents : agents.filter((item) => capacityState(item) === chosenState.key),
    [agents, chosenState],
  );
  const chooseState = (state: CapacityState) => {
    setStateParam(chosenState?.key === state ? '' : state);
  };

  return (
    <>
      <PoolChips
        pools={data.pools.map((candidate) => ({
          poolId: candidate.poolId,
          poolName: candidate.poolName,
          count: candidate.total,
          countLabel: agentCount(candidate.total),
          warning: candidate.offline > 0 ? `${String(candidate.offline)} offline` : undefined,
        }))}
        allCount={data.pools.reduce((total, candidate) => total + candidate.total, 0)}
        allCountLabel={agentCount(data.pools.reduce((total, candidate) => total + candidate.total, 0))}
        selected={selected}
        onSelect={choose}
      />
      {missing ? (
        <p role="status" className="text-sm text-muted-foreground">
          The pool in the link is no longer listed, so all pools are shown.
        </p>
      ) : null}
      {all.isPending ? (
        <Loading label="Loading agents" />
      ) : all.isError ? (
        <ErrorPanel message="Agents could not be loaded." onRetry={() => void all.refetch()} />
      ) : (
        <>
          <div className="grid gap-6 lg:grid-cols-2">
            <CapacityPanel
              scope={scope}
              agents={agents}
              freshness={data.freshness}
              driftedAgents={chosenPools.reduce((total, candidate) => total + candidate.driftedAgents, 0)}
              chosenState={chosenState?.key ?? null}
              onChooseState={chooseState}
            />
            <AgentsOverTime connectionId={connectionId} pool={pool} scope={scope} />
          </div>
          <AgentLoadPanel connectionId={connectionId} pool={pool} scope={scope} />
          <GlassCard>
            <section aria-labelledby="agents-heading" className="flex flex-col gap-4 p-6">
              <div className="flex flex-wrap items-center justify-between gap-3">
                <h2 id="agents-heading" className="text-lg font-semibold">
                  {chosenState !== undefined
                    ? `${chosenState.name} agents in ${scope}`
                    : pool === undefined
                      ? 'All agents'
                      : `${pool.poolName} agents`}
                </h2>
                {chosenState === undefined ? null : (
                  <Button
                    size="sm"
                    variant="outline"
                    aria-label="Clear the state filter"
                    onClick={() => {
                      setStateParam('');
                    }}
                  >
                    <X aria-hidden="true" className="size-3.5" />
                    Clear
                  </Button>
                )}
              </div>
              {shown.length === 0 ? (
                <p className="text-sm text-muted-foreground">
                  {chosenState !== undefined
                    ? `No ${chosenState.name.toLowerCase()} agents in ${pool === undefined ? 'any pool' : 'this pool'}.`
                    : pool === undefined
                      ? 'No agents in any pool.'
                      : 'No agents in this pool.'}
                </p>
              ) : (
                <AgentTable
                  // A fresh table per choice: never reuse one table's paging across pools.
                  key={selected}
                  caption={
                    chosenState !== undefined
                      ? `${chosenState.name} agents in ${scope}`
                      : pool === undefined
                        ? 'Agents in all pools'
                        : `${pool.poolName} agents`
                  }
                  agents={shown}
                  baselines={baselines}
                  showPool={pool === undefined}
                  pageResetKey={chosenState?.key ?? ''}
                />
              )}
            </section>
          </GlassCard>
        </>
      )}
    </>
  );
}

function agentCount(count: number): string {
  return count === 1 ? '1 agent' : `${String(count)} agents`;
}
