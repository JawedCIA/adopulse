import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import { minutesAgo, problem, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

import type { PersonAccessResponse, ProjectAccessResponse } from './api';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';
// Azure DevOps identity ids are GUIDs, not always standard UUIDs (this one is the mock's Mock User 10).
const personId = '0000000a-0000-0000-7072-000000000000';

function projectAccess(overrides: Partial<ProjectAccessResponse> = {}): ProjectAccessResponse {
  return {
    connectionId,
    collection: 'DefaultCollection',
    project: 'Platform',
    groups: [
      {
        name: 'Contributors',
        access: 'Contributor',
        custom: false,
        people: 9,
        peopleCapped: false,
        members: [
          {
            name: 'MOCK\\App-Devs',
            account: 'MOCK\\App-Devs',
            kind: 'adGroup',
            members: [{ name: '<b>Mock</b> User 01', account: 'MOCK\\user01', kind: 'user', members: null }],
          },
          {
            name: '[Platform]\\Platform Team',
            account: '[Platform]\\Platform Team',
            kind: 'azureDevOpsGroup',
            members: null,
          },
        ],
      },
      {
        name: 'Release Approvers',
        access: 'Custom',
        custom: true,
        people: 1,
        peopleCapped: false,
        members: [],
      },
    ],
    teams: [
      {
        name: 'Platform Team',
        members: [
          { name: 'Mock User 01', account: 'MOCK\\user01', isTeamAdmin: true },
          { name: 'Mock User 02', account: 'MOCK\\user02', isTeamAdmin: false },
        ],
      },
    ],
    customGroupsListed: true,
    readAt: minutesAgo(0),
    ...overrides,
  };
}

const matches: PersonAccessResponse = {
  connectionId,
  collection: 'DefaultCollection',
  matches: [
    { id: personId, name: 'Mock User 10', account: 'MOCK\\user10', kind: 'user' },
    {
      id: '0000000b-0000-0000-7072-000000000000',
      name: 'Mock User 11',
      account: 'MOCK\\user11',
      kind: 'user',
    },
  ],
  access: null,
  readAt: minutesAgo(0),
};

const personAccess: PersonAccessResponse = {
  connectionId,
  collection: 'DefaultCollection',
  matches: [],
  access: {
    id: personId,
    name: 'Mock User 10',
    account: 'MOCK\\user10',
    kind: 'user',
    truncated: false,
    projects: [
      { project: 'Platform', group: 'Project Administrators', access: 'Project Administrator', path: [] },
      {
        project: 'Platform',
        group: 'Contributors',
        access: 'Contributor',
        path: ['MOCK\\Leads', 'MOCK\\App-Devs'],
      },
    ],
  },
  readAt: minutesAgo(0),
};

function serve(project: () => Response | Promise<Response> = () => HttpResponse.json(projectAccess())) {
  const projectRequests: URL[] = [];
  const personRequests: URL[] = [];
  server.use(
    http.get('*/api/connections', () =>
      HttpResponse.json([
        { id: connectionId, name: 'Prod ADO', collections: ['DefaultCollection', 'Archive'] },
      ]),
    ),
    http.get('*/api/admin/access/projects', ({ request }) => {
      const collection = new URL(request.url).searchParams.get('collection') ?? 'DefaultCollection';
      return HttpResponse.json({
        connectionId,
        collections: ['DefaultCollection', 'Archive'],
        collection,
        projects: collection === 'Archive' ? ['Legacy'] : ['Payments', 'Platform'],
      });
    }),
    http.get('*/api/admin/access/project', ({ request }) => {
      projectRequests.push(new URL(request.url));
      return project();
    }),
    http.get('*/api/admin/access/person', ({ request }) => {
      const url = new URL(request.url);
      personRequests.push(url);
      return HttpResponse.json(url.searchParams.has('id') ? personAccess : matches);
    }),
  );
  return { projectRequests, personRequests };
}

describe('access page', () => {
  it('asks Admins to add a connection when there is none', async () => {
    renderApp('/access');

    expect(await screen.findByText('No Azure DevOps connection yet')).toBeInTheDocument();
  });

  it('tells other users the page is for administrators and asks for nothing', async () => {
    server.use(http.get('*/api/me', () => HttpResponse.json(viewerUser)));
    const { projectRequests, personRequests } = serve();
    renderApp('/access?project=Platform');

    expect(await screen.findByText('For administrators')).toBeInTheDocument();
    expect(projectRequests).toHaveLength(0);
    expect(personRequests).toHaveLength(0);
  });

  it('lists every project of the collection and reads nothing until one is chosen', async () => {
    const { projectRequests } = serve();
    renderApp('/access');

    expect(
      await screen.findByText('Choose a project to see its groups, their members, and its teams.'),
    ).toBeInTheDocument();
    const picker = await screen.findByRole('combobox', { name: 'Project' });
    await waitFor(() => {
      expect(
        within(picker)
          .getAllByRole('option')
          .map((option) => option.textContent),
      ).toEqual(['Choose a project', 'Payments', 'Platform']);
    });
    expect(projectRequests).toHaveLength(0);
  });

  it('shows a loading state while access is read from Azure DevOps', async () => {
    serve(async () => {
      await delay('infinite');
      return HttpResponse.json({});
    });
    renderApp('/access?project=Platform');

    expect(
      await screen.findByRole('status', { name: 'Reading access from Azure DevOps' }),
    ).toBeInTheDocument();
  });

  it('explains when the connection may not read identities', async () => {
    serve(() =>
      HttpResponse.json(
        {
          type: 'urn:adopulse:problem:ado-not-permitted',
          title: 'Not permitted',
          status: 403,
          detail: "This connection's account is not allowed to read identities and groups in Azure DevOps.",
        },
        { status: 403, headers: { 'Content-Type': 'application/problem+json' } },
      ),
    );
    renderApp('/access?project=Platform');

    expect(await screen.findByText('Not permitted')).toBeInTheDocument();
    expect(screen.getByText(/not allowed to read identities/)).toBeInTheDocument();
  });

  it('tells refused credentials apart', async () => {
    serve(() =>
      HttpResponse.json(
        { type: 'urn:adopulse:problem:ado-credentials-refused', title: 'Credentials refused', status: 403 },
        { status: 403, headers: { 'Content-Type': 'application/problem+json' } },
      ),
    );
    renderApp('/access?project=Platform');

    expect(await screen.findByText('Credentials refused')).toBeInTheDocument();
    expect(screen.getByText(/Run Test connection in Settings/)).toBeInTheDocument();
  });

  it('asks to wait after too many lookups', async () => {
    serve(() => problem(429, 'Too many requests'));
    renderApp('/access?project=Platform');

    expect(await screen.findByText(/Too many lookups in a short time/)).toBeInTheDocument();
  });

  it('says when Azure DevOps could not be read, with a retry', async () => {
    serve(() => problem(502, 'Azure DevOps could not be read'));
    renderApp('/access?project=Platform');

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Azure DevOps could not be read. Try again in a moment.');
    expect(within(alert).getByRole('button', { name: 'Try again' })).toBeInTheDocument();
  });

  it('says when an answer cannot be read, instead of blaming the API', async () => {
    serve(() => HttpResponse.json({ unexpected: true }));
    renderApp('/access?project=Platform');

    expect(
      await screen.findByText(/answered with something this page does not understand/),
    ).toBeInTheDocument();
  });

  it('offers a retry when access could not be read', async () => {
    let calls = 0;
    serve(() => {
      calls += 1;
      return calls === 1 ? problem(500, 'Server error') : HttpResponse.json(projectAccess());
    });
    const { user } = renderApp('/access?project=Platform');

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Access could not be read.');
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('region', { name: 'Contributors' })).toBeInTheDocument();
  });

  it('says when there is no such project', async () => {
    serve(() => problem(404, 'Project not found'));
    renderApp('/access?project=Nope');

    expect(await screen.findByText('No project named Nope in this collection.')).toBeInTheDocument();
  });

  it('shows each group with its access, its people, and members marked in words, names as text', async () => {
    const { projectRequests } = serve();
    const { user } = renderApp('/access?project=Platform');

    const contributors = await screen.findByRole('region', { name: 'Contributors' });
    expect(contributors).toHaveTextContent('Contributor · 9 people');
    expect(within(contributors).getByText('AD group')).toBeInTheDocument();
    expect(within(contributors).getByText('Azure DevOps group')).toBeInTheDocument();
    await user.click(within(contributors).getByText('MOCK\\App-Devs'));
    expect(within(contributors).getByText('<b>Mock</b> User 01')).toBeInTheDocument();
    expect(document.querySelector('b')).toBeNull();
    expect(screen.getByRole('region', { name: 'Release Approvers' })).toHaveTextContent('Custom group');
    const team = screen.getByRole('region', { name: 'Team: Platform Team' });
    expect(
      within(team)
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual(['Mock User 01MOCK\\user01Team admin', 'Mock User 02MOCK\\user02']);
    expect(projectRequests.at(-1)?.searchParams.get('project')).toBe('Platform');
  });

  it('says when custom groups could not be listed', async () => {
    serve(() => HttpResponse.json(projectAccess({ customGroupsListed: false })));
    renderApp('/access?project=Platform');

    expect(await screen.findByText(/Custom groups could not be listed/)).toBeInTheDocument();
  });

  it('chooses a project and keeps it in the address', async () => {
    const { projectRequests } = serve();
    const { user, router } = renderApp('/access');

    const picker = await screen.findByRole('combobox', { name: 'Project' });
    await screen.findByRole('option', { name: 'Payments' });
    await user.selectOptions(picker, 'Payments');

    await waitFor(() => {
      expect(projectRequests.at(-1)?.searchParams.get('project')).toBe('Payments');
    });
    expect(projectRequests.at(-1)?.searchParams.get('collection')).toBe('DefaultCollection');
    expect(router.state.location.search).toBe('?project=Payments');
  });

  it('switches collection, lists its projects, and keeps it in the address', async () => {
    const { projectRequests, personRequests } = serve();
    const { user, router } = renderApp('/access?project=Platform');

    await screen.findByRole('region', { name: 'Contributors' });
    await user.selectOptions(screen.getByRole('combobox', { name: 'Collection' }), 'Archive');

    expect(await screen.findByRole('option', { name: 'Legacy' })).toBeInTheDocument();
    expect(router.state.location.search).toBe('?collection=Archive');
    expect(projectRequests).toHaveLength(1);
    await user.click(screen.getByRole('tab', { name: 'By person or group' }));
    await user.type(screen.getByLabelText('Name, account, or email'), 'user10');
    await user.click(screen.getByRole('button', { name: 'Search' }));
    await waitFor(() => {
      expect(personRequests.at(-1)?.searchParams.get('collection')).toBe('Archive');
    });
  });

  it('searches people and AD groups, then shows each project, the access, and the path', async () => {
    const { personRequests } = serve();
    const { user, router } = renderApp('/access?tab=person');

    await user.type(await screen.findByLabelText('Name, account, or email'), 'user10');
    await user.click(screen.getByRole('button', { name: 'Search' }));
    await user.click(await screen.findByRole('button', { name: /Mock User 10/ }));

    const table = await screen.findByRole('table', { name: 'Projects Mock User 10 can reach' });
    expect(
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => row.textContent),
    ).toEqual([
      'PlatformProject AdministratorProject AdministratorsDirect member',
      'PlatformContributorContributorsMOCK\\Leads › MOCK\\App-Devs',
    ]);
    expect(personRequests[0]?.searchParams.get('search')).toBe('user10');
    expect(router.state.location.search).toBe(`?tab=person&search=user10&id=${personId}`);
  });

  it('sorts its projects by a column, kept in the address (F-080)', async () => {
    serve();
    const { user, router } = renderApp('/access?tab=person');

    await user.type(await screen.findByLabelText('Name, account, or email'), 'user10');
    await user.click(screen.getByRole('button', { name: 'Search' }));
    await user.click(await screen.findByRole('button', { name: /Mock User 10/ }));
    const table = await screen.findByRole('table', { name: 'Projects Mock User 10 can reach' });
    const groups = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getAllByRole('cell')[1]?.textContent);
    expect(groups()).toEqual(['Project Administrators', 'Contributors']);

    await user.click(within(table).getByRole('button', { name: 'Group' }));

    expect(groups()).toEqual(['Contributors', 'Project Administrators']);
    expect(router.state.location.search).toContain('sort.person-access=group%3Aasc');
  });

  it('keeps every result listed and opens the chosen one in place, closing it on a second click', async () => {
    serve();
    const { user, router } = renderApp('/access?tab=person&search=user1');

    const chosen = await screen.findByRole('button', { name: /Mock User 10/ });
    await user.click(chosen);
    await screen.findByRole('table', { name: 'Projects Mock User 10 can reach' });

    const results = screen.getByRole('list', { name: 'Matches' });
    expect(within(results).getByRole('button', { name: /Mock User 11/ })).toHaveAttribute(
      'aria-expanded',
      'false',
    );
    expect(chosen).toHaveAttribute('aria-expanded', 'true');
    // The access opens right under the chosen result.
    expect(
      within(results).getByRole('table', { name: 'Projects Mock User 10 can reach' }),
    ).toBeInTheDocument();

    await user.click(chosen);
    expect(screen.queryByRole('table', { name: 'Projects Mock User 10 can reach' })).toBeNull();
    expect(router.state.location.search).toBe('?tab=person&search=user1');
  });

  it('starts a new search afresh, dropping the person chosen before', async () => {
    serve();
    const { user, router } = renderApp(`/access?tab=person&search=old&id=${personId}`);

    await screen.findByRole('table', { name: 'Projects Mock User 10 can reach' });
    const box = screen.getByLabelText('Name, account, or email');
    await user.clear(box);
    await user.type(box, 'user10');
    await user.click(screen.getByRole('button', { name: 'Search' }));

    await waitFor(() => {
      expect(router.state.location.search).toBe('?tab=person&search=user10');
    });
    expect(await screen.findByRole('button', { name: /Mock User 10/ })).toBeInTheDocument();
  });

  it('says when a search finds nobody', async () => {
    serve();
    server.use(http.get('*/api/admin/access/person', () => HttpResponse.json({ ...matches, matches: [] })));
    renderApp('/access?tab=person&search=zzz');

    expect(await screen.findByText('Nobody found for zzz.')).toBeInTheDocument();
  });

  it('has no serious accessibility violations with data', async () => {
    serve();
    renderApp('/access?project=Platform');
    await screen.findByRole('region', { name: 'Contributors' });

    const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
    expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
  });
});
