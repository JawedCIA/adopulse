import { ArrowRight, CircleCheck, CircleSlash, CircleX, Layers, TriangleAlert } from 'lucide-react';
import { useMemo, useState } from 'react';
import { Link } from 'react-router';

import { PageHeader } from '@/app/page-header';
import { EmptyState } from '@/components/empty-state';
import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import { durationSince, humanize } from '@/features/agents/format';
import { isAdmin, useCurrentUser } from '@/features/auth/current-user';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { ErrorPanel, Loading, StaleBanner } from '@/features/ops/board-states';
import { formatHours, formatRate } from '@/features/trends/api';
import { themeColor } from '@/lib/charts';
import { Chart, useThemeValues } from '@/lib/charts/chart';
import { useSearchValue } from '@/lib/use-search-value';
import { cn } from '@/lib/utils';

import {
  environmentKinds,
  environmentWindows,
  useEnvironments,
  type EnvironmentFlow,
  type EnvironmentKind,
  type EnvironmentNameSummary,
  type EnvironmentSummary,
  type EnvironmentWindow,
} from './api';
import { environmentChartOptions, environmentSeries } from './environment-chart-options';

const title = 'Environments';
const summary = 'Deployments to each environment, from Dev to Production.';
const windowLabel: Record<EnvironmentWindow, string> = { '30d': 'Last 30 days', '90d': 'Last 90 days' };
const kindLabel: Record<EnvironmentKind, string> = { all: 'All', yaml: 'YAML', release: 'Classic release' };

/**
 * Deployments per environment (F-067) for the connection chosen in the header: a tile per environment name across
 * projects, weekly deployments per name as a chart with a table view, and every environment in a table. The window,
 * project, and environment are kept in the address.
 */
export function EnvironmentsPage() {
  const user = useCurrentUser();
  const admin = isAdmin(user.data);
  const { connections, current } = useSelectedConnection();
  const [windowValue, setWindow] = useSearchValue('window');
  const [project, setProject] = useSearchValue('project');
  const [environment, setEnvironment] = useSearchValue('environment');
  const [collection, setCollection] = useSearchValue('collection');
  const [kindValue, setKind] = useSearchValue('kind');
  const kind: EnvironmentKind = (environmentKinds as readonly string[]).includes(kindValue)
    ? (kindValue as EnvironmentKind)
    : 'all';
  const window: EnvironmentWindow = (environmentWindows as readonly string[]).includes(windowValue)
    ? (windowValue as EnvironmentWindow)
    : '30d';
  const environments = useEnvironments(current?.id, window, { collection, project, environment, kind });

  return (
    <div className="mx-auto min-w-0 max-w-6xl">
      <PageHeader title={title} summary={summary} />
      {render()}
    </div>
  );

  function render() {
    if (connections.isPending) {
      return <Loading label="Loading environments" />;
    }
    if (connections.isError) {
      return (
        <ErrorPanel message="Connections could not be loaded." onRetry={() => void connections.refetch()} />
      );
    }
    if (current === undefined) {
      return (
        <EmptyState icon={Layers} title="No Azure DevOps connection yet">
          {admin ? (
            <p>
              Environments appear here once a connection is added.{' '}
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
    if (environments.isPending) {
      return <Loading label="Loading environments" />;
    }
    if (environments.isError) {
      return (
        <ErrorPanel message="Environments could not be loaded." onRetry={() => void environments.refetch()} />
      );
    }
    const data = environments.data;
    const filtered = project !== '' || environment !== '' || collection !== '' || kind !== 'all';
    if (data.environments.length === 0 && !filtered) {
      const collected = data.freshness.some((freshness) => freshness.collectorState !== 'never');
      return (
        <div className="flex min-w-0 flex-col gap-6">
          <StaleBanner freshness={data.freshness} />
          {collected ? (
            <EmptyState icon={Layers} title="No environments found">
              <p>
                Deployments are counted for YAML pipelines that deploy to Azure DevOps environments. No
                project of this connection has an environment yet. Classic release pipelines are not covered.
              </p>
            </EmptyState>
          ) : (
            <EmptyState icon={Layers} title="Not collected yet">
              <p>
                The collector reads environments and their deployments every 15 minutes. They appear here
                after its first run.
              </p>
            </EmptyState>
          )}
        </div>
      );
    }
    const projects =
      project !== '' && !data.projects.includes(project) ? [...data.projects, project] : data.projects;
    const names =
      environment !== '' && !data.environmentNames.includes(environment)
        ? [...data.environmentNames, environment]
        : data.environmentNames;
    return (
      <div className="flex min-w-0 flex-col gap-6">
        <StaleBanner freshness={data.freshness} />
        <div className="flex flex-wrap items-center gap-4">
          <div
            role="group"
            aria-label="Time window"
            className="inline-flex rounded-md border border-control-border p-0.5"
          >
            {environmentWindows.map((option) => (
              <button
                key={option}
                type="button"
                aria-pressed={option === window}
                onClick={() => {
                  setWindow(option === '30d' ? '' : option);
                }}
                className={cn(
                  'rounded px-3 py-1 text-sm',
                  option === window
                    ? 'bg-accent text-on-accent'
                    : 'text-muted-foreground hover:text-foreground',
                )}
              >
                {windowLabel[option]}
              </button>
            ))}
          </div>
          <div
            role="group"
            aria-label="Kind"
            className="inline-flex rounded-md border border-control-border p-0.5"
          >
            {environmentKinds.map((option) => (
              <button
                key={option}
                type="button"
                aria-pressed={option === kind}
                onClick={() => {
                  setKind(option === 'all' ? '' : option);
                }}
                className={cn(
                  'rounded px-3 py-1 text-sm',
                  option === kind
                    ? 'bg-accent text-on-accent'
                    : 'text-muted-foreground hover:text-foreground',
                )}
              >
                {kindLabel[option]}
              </button>
            ))}
          </div>
          {data.collections.length > 1 ? (
            <Filter
              label="Collection"
              value={collection}
              all="All collections"
              options={data.collections}
              onChange={(value) => {
                // Projects belong to a collection: a new collection starts without a project.
                setCollection(value, { project: '' });
              }}
            />
          ) : null}
          <Filter
            label="Project"
            value={project}
            all="All projects"
            options={projects}
            onChange={setProject}
          />
          <Filter
            label="Environment"
            value={environment}
            all="All environments"
            options={names}
            onChange={setEnvironment}
          />
        </div>
        {data.environments.length === 0 ? (
          <p className="text-sm text-muted-foreground">No environment matches these filters.</p>
        ) : (
          <>
            <NameTiles names={data.names} />
            <FlowSection flows={data.flows} />
            <WeeklyChart weeks={data.weeks} names={data.names} />
            <EnvironmentTable environments={data.environments} />
          </>
        )}
      </div>
    );
  }
}

function Filter({
  label,
  value,
  all,
  options,
  onChange,
}: {
  label: string;
  value: string;
  all: string;
  options: string[];
  onChange: (value: string) => void;
}) {
  return (
    <label className="flex items-center gap-2 text-sm">
      <span>{label}</span>
      <select
        value={value}
        onChange={(event) => {
          onChange(event.target.value);
        }}
        className="h-9 rounded-md border border-control-border bg-surface px-2 text-sm"
      >
        <option value="">{all}</option>
        {options.map((option) => (
          <option key={option} value={option}>
            {option}
          </option>
        ))}
      </select>
    </label>
  );
}

const plural = (count: number, word: string) => `${String(count)} ${word}${count === 1 ? '' : 's'}`;

/** Green from 90%, amber from 70%, red below; nothing when there were no deployments. */
function RateIcon({ rate }: { rate: number | null }) {
  if (rate === null) {
    return <CircleSlash aria-hidden="true" className="size-5 text-muted-foreground" />;
  }
  if (rate >= 0.9) {
    return <CircleCheck aria-hidden="true" className="size-5 text-success" />;
  }
  return rate >= 0.7 ? (
    <TriangleAlert aria-hidden="true" className="size-5 text-warning" />
  ) : (
    <CircleX aria-hidden="true" className="size-5 text-failure" />
  );
}

function NameTiles({ names }: { names: EnvironmentNameSummary[] }) {
  return (
    <section
      aria-label="Environments by name"
      className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4"
    >
      {names.map((name) => (
        <GlassCard key={name.name}>
          <div role="group" aria-label={name.name} className="flex flex-col gap-1 p-4">
            <p className="flex items-center justify-between gap-2 text-sm text-muted-foreground">
              <span className="truncate" title={name.name}>
                {name.name}
              </span>
              <RateIcon rate={name.successRate} />
            </p>
            <p className="text-2xl font-semibold tabular-nums">{name.deployments}</p>
            <p className="text-xs text-muted-foreground">
              {`${name.successRate === null ? 'no deployments' : `${formatRate(name.successRate)} successful`} · ${plural(name.environments, 'environment')}`}
            </p>
          </div>
        </GlassCard>
      ))}
    </section>
  );
}

function WeeklyChart({ weeks, names }: { weeks: string[]; names: EnvironmentNameSummary[] }) {
  const [asTable, setAsTable] = useState(false);
  const colors = useThemeValues(() => ({
    series: [
      themeColor('--app-chart-2', '#4c58d9'),
      themeColor('--app-chart-1', '#00876a'),
      themeColor('--app-cat-inprogress', '#cc4d8c'),
      themeColor('--app-cat-resolved', '#b87700'),
      themeColor('--app-chart-3', '#c2352b'),
      themeColor('--app-cat-completed', '#00573f'),
    ],
    other: themeColor('--app-chart-neutral', '#858399'),
    text: themeColor('--ap-fg', '#14142b'),
    muted: themeColor('--app-muted-fg', '#5c5c76'),
    grid: themeColor('--app-glass-border', '#d9d9e3'),
    surface: themeColor('--ap-surface', '#ffffff'),
  }));
  const series = useMemo(() => environmentSeries(names, weeks.length), [names, weeks.length]);
  const options = useMemo(() => environmentChartOptions(weeks, series, colors), [weeks, series, colors]);
  return (
    <GlassCard className="min-w-0">
      <section aria-label="Deployments per week" className="flex min-w-0 flex-col gap-3 p-5">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 className="text-base font-semibold">Deployments per week</h2>
          <Button
            variant="outline"
            size="sm"
            onClick={() => {
              setAsTable(!asTable);
            }}
          >
            {asTable ? 'Show as chart' : 'Show as table'}
          </Button>
        </div>
        {asTable ? (
          <div className="overflow-x-auto">
            <table className="w-full text-left text-sm">
              <caption className="sr-only">Deployments per week by environment</caption>
              <thead>
                <tr className="border-b border-glass-border">
                  <th scope="col" className="px-3 py-2 font-medium text-muted-foreground">
                    Week of
                  </th>
                  {series.map((line) => (
                    <th key={line.name} scope="col" className="px-3 py-2 font-medium text-muted-foreground">
                      {line.name}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {weeks.map((week, index) => (
                  <tr key={week} className="border-b border-glass-border last:border-0">
                    <th scope="row" className="px-3 py-1.5 font-normal">
                      {week}
                    </th>
                    {series.map((line) => (
                      <td key={line.name} className="px-3 py-1.5 tabular-nums">
                        {line.values[index] ?? 0}
                      </td>
                    ))}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : (
          <Chart options={options} label="Deployments per week by environment" height={260} />
        )}
      </section>
    </GlassCard>
  );
}

/**
 * Each project's stages in order, Dev to Production: one row per project for its YAML environments and one per
 * classic release pipeline, each stage with its deployments, success rate, and last deployment.
 */
function FlowSection({ flows }: { flows: EnvironmentFlow[] }) {
  return (
    <GlassCard className="min-w-0">
      <section aria-label="Pipeline flow" className="flex min-w-0 flex-col gap-4 p-5">
        <div className="flex flex-col gap-1">
          <h2 className="text-base font-semibold">Pipeline flow</h2>
          {flows.some((flow) => flow.orderFromNames) ? (
            <p className="text-xs text-muted-foreground">
              Classic release stages follow their pipeline&apos;s order. YAML environments have no order in
              Azure DevOps, so they are placed by their names: dev, test or QA, UAT, staging, pre-production,
              production, then the rest.
            </p>
          ) : null}
        </div>
        {flows.map((flow) => {
          const label = `${flow.project} · ${flow.kind === 'release' ? (flow.pipeline ?? 'Classic release') : 'YAML environments'}`;
          return (
            <div
              key={`${flow.collection}/${flow.project}/${flow.kind}/${flow.pipeline ?? ''}`}
              className="flex min-w-0 flex-col gap-2"
            >
              <p className="text-sm font-medium">{label}</p>
              <ol aria-label={label} className="flex min-w-0 flex-wrap items-stretch gap-2">
                {flow.stages.map((stage, index) => (
                  <li
                    key={`${stage.kind}/${String(stage.environmentId)}`}
                    className="flex items-center gap-2"
                  >
                    {index > 0 ? (
                      <ArrowRight aria-hidden="true" className="size-4 shrink-0 text-muted-foreground" />
                    ) : null}
                    <div className="flex min-w-32 flex-col gap-0.5 rounded-md border border-glass-border px-3 py-2">
                      <span className="flex items-center justify-between gap-2 text-sm font-medium">
                        <span className="truncate" title={stage.name}>
                          {stage.name}
                        </span>
                        <RateIcon rate={stage.successRate} />
                      </span>
                      <span className="text-lg font-semibold tabular-nums">{stage.deployments}</span>
                      <span className="text-xs text-muted-foreground">
                        {stage.successRate === null
                          ? 'no deployments'
                          : `${formatRate(stage.successRate)} · ${
                              stage.lastDeployment === null
                                ? 'none yet'
                                : `${durationSince(stage.lastDeployment.finishTime)} ago`
                            }`}
                      </span>
                    </div>
                  </li>
                ))}
              </ol>
            </div>
          );
        })}
      </section>
    </GlassCard>
  );
}

function ResultIcon({ result }: { result: string }) {
  if (result === 'succeeded') {
    return <CircleCheck aria-hidden="true" className="size-4 shrink-0 text-success" />;
  }
  if (result === 'succeededWithIssues') {
    return <TriangleAlert aria-hidden="true" className="size-4 shrink-0 text-warning" />;
  }
  if (result === 'failed' || result === 'abandoned') {
    return <CircleX aria-hidden="true" className="size-4 shrink-0 text-failure" />;
  }
  return <CircleSlash aria-hidden="true" className="size-4 shrink-0 text-muted-foreground" />;
}

function EnvironmentTable({ environments }: { environments: EnvironmentSummary[] }) {
  return (
    <GlassCard className="min-w-0">
      <div className="overflow-x-auto p-2">
        <table className="w-full text-left text-sm">
          <caption className="sr-only">Every environment</caption>
          <thead>
            <tr className="border-b border-glass-border">
              {[
                'Project',
                'Environment',
                'Deployments',
                'Success rate',
                'Last deployment',
                'Time between',
              ].map((heading) => (
                <th key={heading} scope="col" className="px-3 py-2 font-medium text-muted-foreground">
                  {heading}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {environments.map((environment) => (
              <tr
                key={`${environment.collection}/${String(environment.environmentId)}`}
                className="border-b border-glass-border last:border-0"
              >
                <td className="px-3 py-2">{environment.project}</td>
                <th scope="row" className="px-3 py-2 font-medium">
                  <span className="flex flex-col">
                    {environment.name}
                    <span className="text-xs font-normal text-muted-foreground">
                      {environment.kind === 'release'
                        ? `Classic release stage · ${environment.releasePipeline ?? 'release pipeline'}`
                        : 'YAML environment'}
                    </span>
                  </span>
                </th>
                <td className="px-3 py-2 tabular-nums">{environment.deployments}</td>
                <td className="px-3 py-2 tabular-nums">{formatRate(environment.successRate)}</td>
                <td className="px-3 py-2">
                  {environment.lastDeployment === null ? (
                    <span className="text-muted-foreground">None yet</span>
                  ) : (
                    <span className="flex flex-col">
                      <span className="inline-flex items-center gap-1">
                        <ResultIcon result={environment.lastDeployment.result} />
                        {humanize(environment.lastDeployment.result)}
                      </span>
                      <span className="text-xs text-muted-foreground">
                        {`${durationSince(environment.lastDeployment.finishTime)} ago · ${environment.lastDeployment.pipeline}`}
                      </span>
                    </span>
                  )}
                </td>
                <td className="px-3 py-2 tabular-nums">{formatHours(environment.medianHoursBetween)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </GlassCard>
  );
}
