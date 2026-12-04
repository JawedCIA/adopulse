import {
  ArrowRight,
  ChevronDown,
  CircleCheck,
  CircleSlash,
  CircleX,
  Layers,
  TriangleAlert,
} from 'lucide-react';
import { useId, useMemo, useState } from 'react';

import { ApiError } from '@/lib/api-client';
import { Link } from 'react-router';

import { PageHeader } from '@/app/page-header';
import { CollectionFilter, NotCollected, useCollectionFilter } from '@/components/collection-filter';
import { EmptyState } from '@/components/empty-state';
import { SortHeader } from '@/components/sort-header';
import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import { durationSince, humanize } from '@/features/agents/format';
import { isAdmin, useCurrentUser } from '@/features/auth/current-user';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { ErrorPanel, Loading, StaleBanner } from '@/features/ops/board-states';
import { formatHours, formatRate } from '@/features/trends/api';
import { themeColor } from '@/lib/charts';
import { Chart, useThemeValues } from '@/lib/charts/chart';
import { sortRows, useTableSort } from '@/lib/table-sort';
import { useSearchValue } from '@/lib/use-search-value';
import { cn } from '@/lib/utils';

import {
  environmentKinds,
  environmentTiers,
  useEnvironmentTiers,
  useSaveEnvironmentTiers,
  type EnvironmentTier,
  type EnvironmentTiers,
  environmentWindows,
  useEnvironments,
  type EnvironmentFlow,
  type EnvironmentKind,
  type EnvironmentNameSummary,
  type EnvironmentSummary,
  type EnvironmentWindow,
} from './api';
import { environmentChartOptions, environmentSeries } from './environment-chart-options';
import { NowDeploying } from './now-deploying';

const title = 'Environments';
const summary = 'Deployments to each environment, from Dev to Production.';
const windowLabel: Record<EnvironmentWindow, string> = { '30d': 'Last 30 days', '90d': 'Last 90 days' };
const kindLabel: Record<EnvironmentKind, string> = { all: 'All', yaml: 'YAML', release: 'Classic release' };

/**
 * Deployments per environment (F-067) for the connection chosen in the header: deployments in progress and waiting
 * (F-088) above the history, a tile per environment name across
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
  const collectionFilter = useCollectionFilter();
  const { collection } = collectionFilter;
  const [kindValue, setKind] = useSearchValue('kind');
  const [tierValue, setTier] = useSearchValue('tier');
  const [viewValue, setView] = useSearchValue('view');
  const tier = (environmentTiers as readonly string[]).includes(tierValue) ? tierValue : '';
  const view: 'tier' | 'name' = viewValue === 'name' ? 'name' : 'tier';
  const kind: EnvironmentKind = (environmentKinds as readonly string[]).includes(kindValue)
    ? (kindValue as EnvironmentKind)
    : 'all';
  const window: EnvironmentWindow = (environmentWindows as readonly string[]).includes(windowValue)
    ? (windowValue as EnvironmentWindow)
    : '30d';
  const environments = useEnvironments(current?.id, window, { collection, project, environment, kind, tier });

  return (
    <div className="mx-auto min-w-0 max-w-6xl">
      <PageHeader
        title={title}
        summary={summary}
        actions={<CollectionFilter filter={collectionFilter} resets={['project']} />}
      />
      {current !== undefined && (
        <div className="mb-6">
          <NowDeploying connectionId={current.id} collection={collection} />
        </div>
      )}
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
    const filtered =
      project !== '' || environment !== '' || collection !== '' || kind !== 'all' || tier !== '';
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
            <NotCollected icon={Layers}>
              <p>
                The collector reads environments and their deployments every 15 minutes. They appear here
                after its first run.
              </p>
            </NotCollected>
          )}
        </div>
      );
    }
    // Tiles and the chart by tier (the default) or by environment name.
    const groups: EnvironmentNameSummary[] =
      view === 'tier' ? data.tiers.map((summary) => ({ name: summary.tier, ...summary })) : data.names;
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
          <Filter
            label="Tier"
            value={tier}
            all="All tiers"
            options={[...environmentTiers]}
            onChange={setTier}
          />
          <div
            role="group"
            aria-label="Group by"
            className="inline-flex rounded-md border border-control-border p-0.5"
          >
            {(['tier', 'name'] as const).map((option) => (
              <button
                key={option}
                type="button"
                aria-pressed={option === view}
                onClick={() => {
                  setView(option === 'tier' ? '' : option);
                }}
                className={cn(
                  'rounded px-3 py-1 text-sm',
                  option === view
                    ? 'bg-accent text-on-accent'
                    : 'text-muted-foreground hover:text-foreground',
                )}
              >
                {option === 'tier' ? 'By tier' : 'By name'}
              </button>
            ))}
          </div>
        </div>
        {data.environments.length === 0 ? (
          <p className="text-sm text-muted-foreground">No environment matches these filters.</p>
        ) : (
          <>
            <NameTiles
              names={groups}
              label={view === 'tier' ? 'Environments by tier' : 'Environments by name'}
            />
            <WeeklyChart weeks={data.weeks} names={groups} />
            <FlowSection flows={data.flows} />
            <EnvironmentTable environments={data.environments} />
          </>
        )}
        {admin ? <TierPicker connectionId={current.id} /> : null}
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

function NameTiles({ names, label }: { names: EnvironmentNameSummary[]; label: string }) {
  return (
    <section aria-label={label} className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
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
  // Each series' column goes by its name, so a sort keeps its column when the series change.
  const { sort, toggle, ariaSort } = useTableSort('weeks', ['week', ...series.map((line) => line.name)]);
  const rows = sortRows(
    weeks.map((week, index) => ({ week, index })),
    sort,
    (row, column) =>
      column === 'week' ? row.week : (series.find((line) => line.name === column)?.values[row.index] ?? 0),
  );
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
                  <SortHeader
                    sorted={ariaSort('week')}
                    onToggle={() => {
                      toggle('week');
                    }}
                  >
                    Week of
                  </SortHeader>
                  {series.map((line) => {
                    return (
                      <SortHeader
                        key={line.name}
                        sorted={ariaSort(line.name)}
                        onToggle={() => {
                          toggle(line.name);
                        }}
                      >
                        {line.name}
                      </SortHeader>
                    );
                  })}
                </tr>
              </thead>
              <tbody>
                {rows.map(({ week, index }) => (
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
/** Each project's flow, stage by stage; collapsed by default (the user's choice at the F-088 review). */
function FlowSection({ flows }: { flows: EnvironmentFlow[] }) {
  const [open, setOpen] = useState(false);
  const bodyId = useId();
  return (
    <GlassCard className="min-w-0">
      <section aria-label="Pipeline flow" className="flex min-w-0 flex-col gap-4 p-5">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 className="text-base font-semibold">
            <button
              type="button"
              aria-expanded={open}
              aria-controls={bodyId}
              onClick={() => {
                setOpen((value) => !value);
              }}
              className="inline-flex items-center gap-2 rounded-md hover:text-accent focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
            >
              <ChevronDown
                aria-hidden="true"
                className={cn(
                  'size-4 transition-transform motion-reduce:transition-none',
                  open ? '' : '-rotate-90',
                )}
              />
              Pipeline flow
            </button>
          </h2>
          <p className="text-sm text-muted-foreground">
            {flows.length === 1 ? '1 flow' : `${String(flows.length)} flows`}
          </p>
        </div>
        <div id={bodyId} hidden={!open} className="flex min-w-0 flex-col gap-4">
          {open ? <FlowList flows={flows} /> : null}
        </div>
      </section>
    </GlassCard>
  );
}

function FlowList({ flows }: { flows: EnvironmentFlow[] }) {
  return (
    <>
      <div className="flex flex-col gap-1">
        {flows.some((flow) => flow.orderFromNames) ? (
          <p className="text-xs text-muted-foreground">
            Classic release stages follow their pipeline&apos;s order. YAML environments have no order in
            Azure DevOps, so they are placed by their tier (Development, Test, Staging, Production, Other),
            then by name.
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
                <li key={`${stage.kind}/${String(stage.environmentId)}`} className="flex items-center gap-2">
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
    </>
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

const ENVIRONMENT_COLUMNS = [
  { id: 'project', label: 'Project' },
  { id: 'environment', label: 'Environment' },
  { id: 'deployments', label: 'Deployments' },
  { id: 'successRate', label: 'Success rate' },
  { id: 'lastDeployment', label: 'Last deployment' },
  { id: 'between', label: 'Time between' },
] as const;

function EnvironmentTable({ environments }: { environments: EnvironmentSummary[] }) {
  const { sort, toggle, ariaSort } = useTableSort(
    'environments',
    ENVIRONMENT_COLUMNS.map((column) => column.id),
  );
  const rows = sortRows(environments, sort, (environment, column) => {
    switch (column) {
      case 'project':
        return environment.project;
      case 'deployments':
        return environment.deployments;
      case 'successRate':
        return environment.successRate;
      case 'lastDeployment':
        return environment.lastDeployment === null ? null : new Date(environment.lastDeployment.finishTime);
      case 'between':
        return environment.medianHoursBetween;
      default:
        return environment.name;
    }
  });
  return (
    <GlassCard className="min-w-0">
      <div className="overflow-x-auto p-2">
        <table className="w-full text-left text-sm">
          <caption className="sr-only">Every environment</caption>
          <thead>
            <tr className="border-b border-glass-border">
              {ENVIRONMENT_COLUMNS.map((column) => (
                <SortHeader
                  key={column.id}
                  sorted={ariaSort(column.id)}
                  onToggle={() => {
                    toggle(column.id);
                  }}
                >
                  {column.label}
                </SortHeader>
              ))}
            </tr>
          </thead>
          <tbody>
            {rows.map((environment) => (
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

/** Admins choose each environment name's tier (F-068); only changes from the default are saved. */
function TierPicker({ connectionId }: { connectionId: string }) {
  const tiers = useEnvironmentTiers(connectionId, true);
  return (
    <GlassCard className="min-w-0">
      <section aria-label="Environment tiers" className="flex min-w-0 flex-col gap-3 p-5">
        <div className="flex flex-col gap-1">
          <h2 className="text-base font-semibold">Environment tiers</h2>
          <p className="text-sm text-muted-foreground">
            Each environment name has a tier from its words. Change a tier to group names your teams spell
            differently; only Admins see this.
          </p>
        </div>
        {tiers.isPending ? (
          <Loading label="Loading environment tiers" plain />
        ) : tiers.isError ? (
          <ErrorPanel
            message="Environment tiers could not be loaded."
            onRetry={() => void tiers.refetch()}
            plain
          />
        ) : tiers.data.names.length === 0 ? (
          <p className="text-sm text-muted-foreground">No environment names have been collected yet.</p>
        ) : (
          <TierForm key={tiers.data.version} connectionId={connectionId} data={tiers.data} />
        )}
      </section>
    </GlassCard>
  );
}

function TierForm({ connectionId, data }: { connectionId: string; data: EnvironmentTiers }) {
  const [chosen, setChosen] = useState(() => new Map(data.names.map((name) => [name.name, name.tier])));
  const [find, setFind] = useState('');
  const save = useSaveEnvironmentTiers(connectionId);
  const conflict = save.error instanceof ApiError && save.error.status === 409;
  const needle = find.trim().toLowerCase();
  const shown = data.names.filter((name) => name.name.toLowerCase().includes(needle));
  return (
    <form
      onSubmit={(event) => {
        event.preventDefault();
        save.mutate({
          version: data.version,
          names: data.names
            .map((name) => ({ name: name.name, tier: chosen.get(name.name) ?? name.tier }))
            .filter((entry, index) => entry.tier !== data.names[index]?.defaultTier),
        });
      }}
      className="flex flex-col gap-3"
    >
      <label className="flex flex-col gap-1 text-sm">
        <span>Find an environment name</span>
        <input
          value={find}
          onChange={(event) => {
            setFind(event.target.value);
          }}
          className="h-9 w-72 rounded-md border border-control-border bg-surface px-2 text-sm"
        />
      </label>
      {shown.length === 0 ? (
        <p className="text-sm text-muted-foreground">{`Nothing matches ${find}.`}</p>
      ) : null}
      <div className="grid min-w-0 grid-cols-1 gap-x-6 gap-y-2 md:grid-cols-2 xl:grid-cols-3">
        {shown.map((name) => {
          const tier = chosen.get(name.name) ?? name.tier;
          return (
            <label key={name.name} className="flex min-w-0 items-center justify-between gap-2 text-sm">
              <span className="flex min-w-0 flex-col">
                <span className="truncate font-medium" title={name.name}>
                  {name.name}
                </span>
                <span className="text-xs text-muted-foreground">
                  {`${plural(name.environments, 'environment')} · ${tier === name.defaultTier ? 'default' : `set (default ${name.defaultTier})`}`}
                </span>
              </span>
              <select
                aria-label={`Tier of ${name.name}`}
                value={tier}
                onChange={(event) => {
                  const next = new Map(chosen);
                  next.set(name.name, event.target.value as EnvironmentTier);
                  setChosen(next);
                }}
                className="h-9 rounded-md border border-control-border bg-surface px-2 text-sm"
              >
                {data.tiers.map((option) => (
                  <option key={option} value={option}>
                    {option}
                  </option>
                ))}
              </select>
            </label>
          );
        })}
      </div>
      <div className="flex flex-wrap items-center gap-3">
        <Button type="submit" size="sm" disabled={save.isPending}>
          Save
        </Button>
        {save.isSuccess ? (
          <span className="inline-flex items-center gap-1 text-sm text-success">
            <CircleCheck aria-hidden="true" className="size-4" />
            Saved.
          </span>
        ) : null}
        {conflict ? (
          <span role="alert" className="inline-flex items-center gap-1 text-sm">
            <TriangleAlert aria-hidden="true" className="size-4 text-warning" />
            The tiers were changed by someone else since you loaded them. Reload the page to see the change.
          </span>
        ) : save.isError ? (
          <span role="alert" className="text-sm">
            The tiers could not be saved. Try again.
          </span>
        ) : null}
      </div>
    </form>
  );
}
