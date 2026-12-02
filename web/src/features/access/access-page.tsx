import {
  ChevronRight,
  KeyRound,
  Lock,
  ShieldX,
  User,
  Users,
  UsersRound,
  type LucideIcon,
} from 'lucide-react';
import { useState } from 'react';
import { Link } from 'react-router';

import { PageHeader } from '@/app/page-header';
import { CollectionFilter, useCollectionFilter } from '@/components/collection-filter';
import { EmptyState } from '@/components/empty-state';
import { SortHeader } from '@/components/sort-header';
import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import { durationSince } from '@/features/agents/format';
import { isAdmin, useCurrentUser } from '@/features/auth/current-user';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { ErrorPanel, Loading } from '@/features/ops/board-states';
import { ApiError } from '@/lib/api-client';
import { sortRows, useTableSort } from '@/lib/table-sort';
import { useSearchValue } from '@/lib/use-search-value';
import { cn } from '@/lib/utils';

import {
  kindLabel,
  useAccessProjects,
  usePersonAccess,
  useProjectAccess,
  type AccessMember,
  type ProjectAccessResponse,
} from './api';

const title = 'Access';
const summary = 'Who can reach which project, and through which group.';
const notPermitted = 'urn:adopulse:problem:ado-not-permitted';
const credentialsRefused = 'urn:adopulse:problem:ado-credentials-refused';

const kindIcon: Record<string, LucideIcon | undefined> = {
  user: User,
  adGroup: UsersRound,
  azureDevOpsGroup: Users,
};

/**
 * Who has access (F-052), for Admins: by project (its groups, their members with AD groups opening one level, and
 * its teams) or by person or AD group (every project reached, the kind of access, and the groups in between). Read
 * live from Azure DevOps only when asked; the tab, project, search, and chosen identity are kept in the address.
 */
export function AccessPage() {
  const user = useCurrentUser();
  const admin = isAdmin(user.data);
  const { connections, current } = useSelectedConnection();
  const [tab, setTab] = useSearchValue('tab');
  // Permissions exist per collection, so Access looks at exactly one: the chosen one, or the connection's first.
  const collectionFilter = useCollectionFilter();
  const collectionValue = collectionFilter.collection;
  const pickers = useAccessProjects(admin ? current?.id : undefined, collectionValue);
  // Nothing else is asked until the collection is known: from the list, or, if the list failed, the address
  // (empty means the connection's first collection).
  const collection = pickers.data?.collection ?? (pickers.isError ? collectionValue : null);

  return (
    <div className="mx-auto min-w-0 max-w-6xl">
      <PageHeader
        title={title}
        summary={summary}
        actions={
          admin ? (
            // A new collection starts afresh: its own projects and people.
            <CollectionFilter
              filter={collectionFilter}
              allowAll={false}
              resets={['project', 'search', 'id']}
            />
          ) : undefined
        }
      />
      {render()}
    </div>
  );

  function render() {
    if (user.isPending || connections.isPending) {
      return <Loading label="Loading access" />;
    }
    if (!admin) {
      return (
        <EmptyState icon={Lock} title="For administrators">
          <p>Access shows who can reach each project and through which group. Ask an administrator.</p>
        </EmptyState>
      );
    }
    if (connections.isError) {
      return (
        <ErrorPanel message="Connections could not be loaded." onRetry={() => void connections.refetch()} />
      );
    }
    if (current === undefined) {
      return (
        <EmptyState icon={KeyRound} title="No Azure DevOps connection yet">
          <p>
            Access appears here once a connection is added.{' '}
            <Link to="/settings" className="font-medium text-accent underline-offset-4 hover:underline">
              Add a connection in Settings
            </Link>
          </p>
        </EmptyState>
      );
    }
    const person = tab === 'person';
    return (
      <div className="flex min-w-0 flex-col gap-6">
        <div
          role="tablist"
          aria-label="Look at access"
          className="inline-flex w-fit rounded-md border border-control-border p-0.5"
        >
          {[
            { id: '', label: 'By project' },
            { id: 'person', label: 'By person or group' },
          ].map((option) => (
            <button
              key={option.id}
              type="button"
              role="tab"
              id={`access-tab-${option.id || 'project'}`}
              aria-selected={(option.id === 'person') === person}
              aria-controls="access-panel"
              onClick={() => {
                setTab(option.id);
              }}
              className={cn(
                'rounded px-3 py-1 text-sm',
                (option.id === 'person') === person
                  ? 'bg-accent text-on-accent'
                  : 'text-muted-foreground hover:text-foreground',
              )}
            >
              {option.label}
            </button>
          ))}
        </div>
        <div
          role="tabpanel"
          id="access-panel"
          aria-labelledby={`access-tab-${person ? 'person' : 'project'}`}
          className="flex min-w-0 flex-col gap-6"
        >
          {collection === null ? (
            <Loading label="Loading projects" />
          ) : person ? (
            <PersonPanel connectionId={current.id} collection={collection} />
          ) : (
            <ProjectPanel
              connectionId={current.id}
              collection={collection}
              projects={pickers.data?.projects}
              projectsFailed={pickers.isError}
            />
          )}
        </div>
      </div>
    );
  }
}

/** Not permitted, not found, or another failure, in plain words. */
function Failure({ error, notFound, onRetry }: { error: Error; notFound: string; onRetry: () => void }) {
  if (error instanceof ApiError && error.problemType === notPermitted) {
    return (
      <EmptyState icon={ShieldX} title="Not permitted">
        <p>
          This connection&apos;s account is not allowed to read identities and groups in Azure DevOps. Give it
          permission to view identities, or use an account that has it.
        </p>
      </EmptyState>
    );
  }
  if (error instanceof ApiError && error.problemType === credentialsRefused) {
    return (
      <EmptyState icon={ShieldX} title="Credentials refused">
        <p>
          Azure DevOps refused this connection&apos;s credentials. Run Test connection in Settings, and enter
          the token or password again if it has expired.
        </p>
      </EmptyState>
    );
  }
  if (error instanceof ApiError && error.status === 404) {
    return (
      <EmptyState icon={KeyRound} title="Not found">
        <p>{notFound}</p>
      </EmptyState>
    );
  }
  if (error instanceof ApiError && error.status === 429) {
    return (
      <div
        role="alert"
        className="flex flex-col items-start gap-3 rounded-md border border-glass-border p-4 text-sm"
      >
        <p>Too many lookups in a short time. Wait a minute, then try again.</p>
        <Button size="sm" variant="outline" onClick={onRetry}>
          Try again
        </Button>
      </div>
    );
  }
  if (error instanceof ApiError && error.status === 502) {
    return (
      <div
        role="alert"
        className="flex flex-col items-start gap-3 rounded-md border border-glass-border p-4 text-sm"
      >
        <p>Azure DevOps could not be read. Try again in a moment.</p>
        <Button size="sm" variant="outline" onClick={onRetry}>
          Try again
        </Button>
      </div>
    );
  }
  if (error instanceof ApiError && error.status < 400) {
    // The server answered, but with something this page cannot read.
    return (
      <div
        role="alert"
        className="flex flex-col items-start gap-3 rounded-md border border-glass-border p-4 text-sm"
      >
        <p>
          AdoPulse answered with something this page does not understand. Reload the page; if it keeps
          happening, report it.
        </p>
        <Button size="sm" variant="outline" onClick={onRetry}>
          Try again
        </Button>
      </div>
    );
  }
  return <ErrorPanel message="Access could not be read." onRetry={onRetry} />;
}

function ProjectPanel({
  connectionId,
  collection,
  projects,
  projectsFailed,
}: {
  connectionId: string;
  collection: string;
  projects: string[] | undefined;
  projectsFailed: boolean;
}) {
  const [project, setProject] = useSearchValue('project');
  const access = useProjectAccess(connectionId, collection, project);
  // A project named in the address stays choosable even before (or without) the list.
  const choices =
    project !== '' && !(projects ?? []).includes(project) ? [...(projects ?? []), project] : (projects ?? []);

  return (
    <>
      <label className="flex w-fit flex-col gap-1 text-sm">
        <span>Project</span>
        <select
          value={project}
          onChange={(event) => {
            setProject(event.target.value);
          }}
          className="h-9 min-w-64 rounded-md border border-control-border bg-surface px-2 text-sm"
        >
          <option value="">Choose a project</option>
          {choices.map((name) => (
            <option key={name} value={name}>
              {name}
            </option>
          ))}
        </select>
      </label>
      {projectsFailed ? (
        <p className="text-sm text-muted-foreground">The projects could not be listed from Azure DevOps.</p>
      ) : null}
      {project === '' ? (
        <p className="text-sm text-muted-foreground">
          Choose a project to see its groups, their members, and its teams.
        </p>
      ) : access.isPending ? (
        <Loading label="Reading access from Azure DevOps" />
      ) : access.isError ? (
        <Failure
          error={access.error}
          notFound={`No project named ${project} in this collection.`}
          onRetry={() => void access.refetch()}
        />
      ) : (
        <ProjectAccess data={access.data} />
      )}
    </>
  );
}

function ProjectAccess({ data }: { data: ProjectAccessResponse }) {
  return (
    <div className="flex min-w-0 flex-col gap-4">
      <p className="text-sm text-muted-foreground">
        {`Read from Azure DevOps ${durationSince(data.readAt)} ago. Nothing is stored; a new look within 5 minutes uses the same answer.`}
      </p>
      {data.customGroupsListed ? null : (
        <p className="text-sm text-muted-foreground">
          Custom groups could not be listed: the project&apos;s Project Valid Users group did not name its
          members.
        </p>
      )}
      <div className="grid min-w-0 grid-cols-1 gap-4 lg:grid-cols-2">
        {data.groups.map((group) => (
          <GlassCard key={group.name} className="min-w-0">
            <section aria-label={group.name} className="flex min-w-0 flex-col gap-3 p-5">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <h2 className="text-base font-semibold">{group.name}</h2>
                {group.custom ? (
                  <span className="rounded border border-glass-border px-1.5 text-xs text-muted-foreground">
                    Custom group
                  </span>
                ) : null}
              </div>
              <p className="text-sm text-muted-foreground">
                {`${group.access} · ${String(group.people)}${group.peopleCapped ? '+' : ''} people`}
              </p>
              {group.members.length === 0 ? (
                <p className="text-sm text-muted-foreground">No direct members.</p>
              ) : (
                <ul className="flex flex-col gap-1.5 text-sm">
                  {group.members.map((member) => (
                    <MemberLine key={member.account} member={member} />
                  ))}
                </ul>
              )}
            </section>
          </GlassCard>
        ))}
      </div>
      {data.teams.map((team) => (
        <GlassCard key={team.name} className="min-w-0">
          <section aria-label={`Team: ${team.name}`} className="flex min-w-0 flex-col gap-3 p-5">
            <h2 className="text-base font-semibold">{`Team: ${team.name}`}</h2>
            <ul className="flex flex-col gap-1.5 text-sm">
              {team.members.map((member) => (
                <li key={member.account} className="flex flex-wrap items-center gap-2">
                  <span className="font-medium">{member.name}</span>
                  <span className="text-muted-foreground">{member.account}</span>
                  {member.isTeamAdmin ? (
                    <span className="rounded border border-glass-border px-1.5 text-xs text-muted-foreground">
                      Team admin
                    </span>
                  ) : null}
                </li>
              ))}
            </ul>
          </section>
        </GlassCard>
      ))}
    </div>
  );
}

/** A member: an icon and its kind in words; an AD group opens to show who is in it. */
function MemberLine({ member }: { member: AccessMember }) {
  const Icon = kindIcon[member.kind] ?? Users;
  const line = (
    <>
      <Icon aria-hidden="true" className="size-4 shrink-0 text-muted-foreground" />
      <span className="break-all font-medium">{member.name}</span>
      {member.account === member.name ? null : (
        <span className="break-all text-muted-foreground">{member.account}</span>
      )}
      <span className="rounded border border-glass-border px-1.5 text-xs text-muted-foreground">
        {kindLabel[member.kind] ?? member.kind}
      </span>
    </>
  );
  if (member.members === null) {
    return <li className="flex flex-wrap items-center gap-2">{line}</li>;
  }
  return (
    <li>
      <details className="group">
        <summary className="flex cursor-pointer list-none flex-wrap items-center gap-2">
          <ChevronRight
            aria-hidden="true"
            className="size-3.5 shrink-0 transition-transform group-open:rotate-90"
          />
          {line}
        </summary>
        <ul className="ml-6 mt-1.5 flex flex-col gap-1.5 border-l border-glass-border pl-3">
          {member.members.length === 0 ? <li className="text-muted-foreground">No members.</li> : null}
          {member.members.map((child) => (
            <MemberLine key={child.account} member={child} />
          ))}
        </ul>
      </details>
    </li>
  );
}

function PersonPanel({ connectionId, collection }: { connectionId: string; collection: string }) {
  const [search, setSearch] = useSearchValue('search');
  const [id, setId] = useSearchValue('id');
  const [typed, setTyped] = useState(search);
  const results = usePersonAccess(connectionId, collection, search === '' ? null : { search });
  const access = usePersonAccess(connectionId, collection, id === '' ? null : { id });

  function submit(event: { preventDefault: () => void }) {
    event.preventDefault();
    setSearch(typed.trim(), { id: '' });
  }

  // The chosen identity's access: loading, a failure in words, or the table.
  const opened =
    id === '' ? null : access.isPending ? (
      <Loading label="Reading access from Azure DevOps" />
    ) : access.isError ? (
      <Failure
        error={access.error}
        notFound="That person or group was not found."
        onRetry={() => void access.refetch()}
      />
    ) : access.data.access === null ? null : (
      <PersonAccessTable data={access.data.access} />
    );

  return (
    <>
      <form onSubmit={submit} className="flex flex-wrap items-end gap-3">
        <label className="flex flex-col gap-1 text-sm">
          <span>Name, account, or email</span>
          <input
            value={typed}
            aria-describedby="access-search-hint"
            onChange={(event) => {
              setTyped(event.target.value);
            }}
            className="h-9 w-72 rounded-md border border-control-border bg-surface px-2 text-sm"
          />
        </label>
        <Button type="submit" size="sm" disabled={typed.trim() === ''}>
          Search
        </Button>
      </form>
      <p id="access-search-hint" className="-mt-4 text-xs text-muted-foreground">
        Part of a name or account works, and * stands for anything, for example MOCK\user0*. How partial text
        matches depends on the Azure DevOps server.
      </p>
      {search === '' ? (
        // A link may name an identity without a search: show its access alone.
        (opened ?? (
          <p className="text-sm text-muted-foreground">
            Search for a person or an AD group to see every project they can reach.
          </p>
        ))
      ) : results.isPending ? (
        <Loading label="Searching Azure DevOps" />
      ) : results.isError ? (
        <Failure
          error={results.error}
          notFound={`Nobody found for ${search}.`}
          onRetry={() => void results.refetch()}
        />
      ) : results.data.matches.length === 0 ? (
        <p className="text-sm text-muted-foreground">{`Nobody found for ${search}.`}</p>
      ) : (
        <ul aria-label="Matches" className="flex flex-col gap-2">
          {results.data.matches.map((match) => {
            const Icon = kindIcon[match.kind] ?? Users;
            const chosen = match.id === id;
            return (
              <li key={match.id} className="flex flex-col gap-2">
                <button
                  type="button"
                  aria-expanded={chosen}
                  onClick={() => {
                    // A second click closes the chosen one; another opens in its place.
                    setId(chosen ? '' : match.id);
                  }}
                  className={cn(
                    'flex w-full flex-wrap items-center gap-2 rounded-md border bg-surface px-3 py-2 text-left text-sm hover:border-accent',
                    chosen ? 'border-accent' : 'border-glass-border',
                  )}
                >
                  <ChevronRight
                    aria-hidden="true"
                    className={cn('size-3.5 shrink-0 transition-transform', chosen && 'rotate-90')}
                  />
                  <Icon aria-hidden="true" className="size-4 shrink-0 text-muted-foreground" />
                  <span className="font-medium">{match.name}</span>
                  <span className="text-muted-foreground">{match.account}</span>
                  <span className="rounded border border-glass-border px-1.5 text-xs text-muted-foreground">
                    {kindLabel[match.kind] ?? match.kind}
                  </span>
                </button>
                {chosen ? <div className="ml-4">{opened}</div> : null}
              </li>
            );
          })}
        </ul>
      )}
    </>
  );
}

const PERSON_ACCESS_COLUMNS = [
  { id: 'project', label: 'Project' },
  { id: 'access', label: 'Access' },
  { id: 'group', label: 'Group' },
  { id: 'through', label: 'Through' },
] as const;

function PersonAccessTable({ data }: { data: NonNullable<import('./api').PersonAccessResponse['access']> }) {
  const { sort, toggle, ariaSort } = useTableSort(
    'person-access',
    PERSON_ACCESS_COLUMNS.map((column) => column.id),
  );
  const throughOf = (reach: (typeof data.projects)[number]) =>
    reach.path.length === 0 ? 'Direct member' : reach.path.join(' › ');
  const projects = sortRows(data.projects, sort, (reach, column) =>
    column === 'access'
      ? reach.access
      : column === 'group'
        ? reach.group
        : column === 'through'
          ? throughOf(reach)
          : reach.project,
  );
  return (
    <GlassCard className="min-w-0">
      <section aria-labelledby="person-access" className="flex min-w-0 flex-col gap-3 p-6">
        <h2 id="person-access" className="text-lg font-semibold">
          {`${data.name} (${kindLabel[data.kind] ?? data.kind})`}
        </h2>
        <p className="text-sm text-muted-foreground">{data.account}</p>
        {data.truncated ? (
          <p className="text-sm text-muted-foreground">
            The groups go deeper than AdoPulse follows (5 levels, 500 groups); some access may be missing.
          </p>
        ) : null}
        {data.projects.length === 0 ? (
          <p className="text-sm text-muted-foreground">No project access found.</p>
        ) : (
          <div className="min-w-0 overflow-x-auto">
            <table className="w-full text-left text-sm">
              <caption className="sr-only">{`Projects ${data.name} can reach`}</caption>
              <thead>
                <tr className="border-b border-glass-border">
                  {PERSON_ACCESS_COLUMNS.map((column) => (
                    <SortHeader
                      key={column.id}
                      sorted={ariaSort(column.id)}
                      onToggle={() => {
                        toggle(column.id);
                      }}
                      className="whitespace-nowrap"
                    >
                      {column.label}
                    </SortHeader>
                  ))}
                </tr>
              </thead>
              <tbody>
                {projects.map((reach) => (
                  <tr
                    key={`${reach.project}/${reach.group}`}
                    className="border-b border-glass-border last:border-0"
                  >
                    <th scope="row" className="px-3 py-1.5 font-medium">
                      {reach.project}
                    </th>
                    <td className="px-3 py-1.5">{reach.access}</td>
                    <td className="px-3 py-1.5">{reach.group}</td>
                    <td className="break-all px-3 py-1.5 text-muted-foreground">{throughOf(reach)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </GlassCard>
  );
}
