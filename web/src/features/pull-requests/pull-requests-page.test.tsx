import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import type { CollectionFreshness } from '@/features/ops/api';
import { minutesAgo, problem, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

import type { OpenPullRequest, PullRequestsResponse } from './api';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';

function fresh(
  collectorState: CollectionFreshness['collectorState'] = 'ok',
  asOf: string | null = minutesAgo(0),
): CollectionFreshness {
  return { collection: 'DefaultCollection', asOf, collectorState };
}

function pr(id: number, overrides: Partial<OpenPullRequest> = {}): OpenPullRequest {
  return {
    collection: 'DefaultCollection',
    project: 'Platform',
    repository: 'Platform-api',
    pullRequestId: id,
    title: 'Add retry to orders sync',
    createdDate: minutesAgo(60 * 24 * 9),
    ageDays: 9,
    conflicts: false,
    approvals: 0,
    rejections: 0,
    waitingForAuthor: 0,
    requiredWithoutVote: 0,
    url: `https://ado.example.local/tfs/DefaultCollection/Platform/_git/Platform-api/pullrequest/${String(id)}`,
    ...overrides,
  };
}

function response(overrides: Partial<PullRequestsResponse> = {}): PullRequestsResponse {
  return {
    connectionId,
    freshness: [fresh()],
    window: '7d',
    open: {
      total: 6,
      drafts: 2,
      conflicts: 1,
      waitingOnReviewers: 3,
      changesRequested: 2,
      ages: [
        { bucket: 'under1d', count: 2 },
        { bucket: '1to3d', count: 1 },
        { bucket: '3to7d', count: 1 },
        { bucket: '7to30d', count: 1 },
        { bucket: 'over30d', count: 1 },
      ],
    },
    closed: { completed: 12, abandoned: 2, medianHoursToComplete: 6, p90HoursToComplete: 50 },
    repositories: [
      {
        collection: 'DefaultCollection',
        project: 'Platform',
        repository: 'Platform-api',
        open: 4,
        oldestOpenDays: 40,
        completed: 8,
        medianHoursToComplete: 5,
      },
      {
        collection: 'DefaultCollection',
        project: 'Platform',
        repository: 'Platform-web',
        open: 2,
        oldestOpenDays: 0.5,
        completed: 4,
        medianHoursToComplete: null,
      },
    ],
    oldest: [
      pr(17, {
        title: '<b>not bold</b>',
        ageDays: 40,
        conflicts: true,
        rejections: 1,
        waitingForAuthor: 1,
        requiredWithoutVote: 1,
      }),
      pr(21, { approvals: 2, ageDays: 2 }),
    ],
    projects: ['Payments', 'Platform'],
    repositoryChoices: [
      { project: 'Payments', repository: 'Payments' },
      { project: 'Platform', repository: 'Platform-api' },
      { project: 'Platform', repository: 'Platform-web' },
    ],
    ...overrides,
  };
}

function pullRequests(body: PullRequestsResponse | ((url: URL) => PullRequestsResponse) = response()) {
  const requests: URL[] = [];
  server.use(
    http.get('*/api/connections', () => HttpResponse.json([{ id: connectionId, name: 'Prod ADO' }])),
    http.get('*/api/insights/pull-requests', ({ request }) => {
      const url = new URL(request.url);
      requests.push(url);
      return HttpResponse.json(typeof body === 'function' ? body(url) : body);
    }),
  );
  return requests;
}

function tile(label: string) {
  return within(screen.getByRole('region', { name: 'Summary' })).getByRole('group', { name: label });
}

describe('pull requests page', () => {
  it('asks Admins to add a connection when there is none', async () => {
    renderApp('/pull-requests');

    expect(await screen.findByText('No Azure DevOps connection yet')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Add a connection in Settings' })).toHaveAttribute(
      'href',
      '/settings',
    );
  });

  it('tells other users to ask an administrator for a connection', async () => {
    server.use(http.get('*/api/me', () => HttpResponse.json(viewerUser)));
    renderApp('/pull-requests');

    expect(
      await screen.findByText('Ask an administrator to add a connection to Azure DevOps.'),
    ).toBeInTheDocument();
  });

  it('shows a loading state while the pull requests load', async () => {
    pullRequests();
    server.use(
      http.get('*/api/insights/pull-requests', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    renderApp('/pull-requests');

    expect(await screen.findByRole('status', { name: 'Loading pull requests' })).toBeInTheDocument();
  });

  it('offers a retry when the pull requests fail to load', async () => {
    let calls = 0;
    pullRequests();
    server.use(
      http.get('*/api/insights/pull-requests', () => {
        calls += 1;
        return calls === 1 ? problem(500, 'Server error') : HttpResponse.json(response());
      }),
    );
    const { user } = renderApp('/pull-requests');

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Pull requests could not be loaded.');
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));

    expect(await screen.findByRole('region', { name: 'Summary' })).toBeInTheDocument();
  });

  it('says when the pull requests have not been collected yet', async () => {
    pullRequests(response({ freshness: [fresh('never', null)] }));
    renderApp('/pull-requests');

    expect(await within(screen.getByRole('main')).findByText('Not collected yet')).toBeInTheDocument();
  });

  it('says when no pull requests are open or closed in the window', async () => {
    pullRequests(
      response({
        open: { total: 0, drafts: 0, conflicts: 0, waitingOnReviewers: 0, changesRequested: 0, ages: [] },
        closed: { completed: 0, abandoned: 0, medianHoursToComplete: null, p90HoursToComplete: null },
        repositories: [],
        oldest: [],
      }),
    );
    renderApp('/pull-requests');

    expect(await screen.findByText('No pull requests')).toBeInTheDocument();
  });

  it('summarizes open pull requests, drafts apart, and what needs attention', async () => {
    pullRequests();
    renderApp('/pull-requests');

    await screen.findByRole('region', { name: 'Summary' });
    expect(tile('Open')).toHaveTextContent('6+ 2 drafts');
    expect(tile('Waiting on reviewers')).toHaveTextContent('3');
    expect(tile('Changes requested')).toHaveTextContent('2');
    expect(tile('Merge conflicts')).toHaveTextContent('1');
    expect(tile('Completed')).toHaveTextContent('12last 7 days, 2 abandoned');
    expect(tile('Time to complete')).toHaveTextContent('6 hmedian; 90% within 50 h');
  });

  it('draws open pull requests by age with a label, and as a table on request', async () => {
    pullRequests();
    const { user } = renderApp('/pull-requests');

    expect(
      await screen.findByRole('img', {
        name: 'Open pull requests by age, drafts apart: 6 open, 2 older than 7 days',
      }),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Show as table' }));

    const table = screen.getByRole('table', { name: 'Open pull requests by age' });
    expect(
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => row.textContent),
    ).toEqual(['Under 1 day2', '1 to 3 days1', '3 to 7 days1', '7 to 30 days1', 'Over 30 days1']);
  });

  it('lists the oldest open pull requests with titles as text, review state, and safe links', async () => {
    pullRequests();
    renderApp('/pull-requests');

    const table = await screen.findByRole('table', { name: 'Oldest open pull requests' });
    const old = within(table).getByRole('row', { name: /!17/ });
    expect(
      within(old)
        .getAllByRole('cell')
        .map((cell) => cell.textContent),
    ).toEqual([
      '!17 <b>not bold</b>(opens in Azure DevOps)Merge conflicts',
      'Platform-apiPlatform',
      '40 d',
      '1 rejected1 waiting for author1 required to vote',
    ]);
    expect(within(within(table).getByRole('row', { name: /!21/ })).getAllByRole('cell')[3]).toHaveTextContent(
      '2 approved',
    );
    const link = within(table).getByRole('link', { name: /!17/ });
    expect(link).toHaveAttribute(
      'href',
      'https://ado.example.local/tfs/DefaultCollection/Platform/_git/Platform-api/pullrequest/17',
    );
    expect(link).toHaveAttribute('target', '_blank');
    expect(link).toHaveAttribute('rel', 'noopener noreferrer');
    expect(document.querySelector('b')).toBeNull();
  });

  it('lists each repository', async () => {
    pullRequests();
    renderApp('/pull-requests');

    const table = await screen.findByRole('table', { name: 'Pull requests by repository' });
    expect(
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) =>
          within(row)
            .getAllByRole('cell')
            .map((cell) => cell.textContent),
        ),
    ).toEqual([
      ['Platform-apiPlatform', '4', '40 d', '8', '5 h'],
      ['Platform-webPlatform', '2', '12 h', '4', '—'],
    ]);
  });

  it('sorts its ages by a column, kept in the address (F-080)', async () => {
    pullRequests();
    const { user, router } = renderApp('/pull-requests');

    await user.click(await screen.findByRole('button', { name: 'Show as table' }));
    const table = screen.getByRole('table', { name: 'Open pull requests by age' });
    const ages = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getByRole('rowheader').textContent);
    expect(ages()[0]).toBe('Under 1 day');

    await user.click(within(table).getByRole('button', { name: 'Open' }));

    expect(ages()).toEqual(['1 to 3 days', '3 to 7 days', '7 to 30 days', 'Over 30 days', 'Under 1 day']);
    expect(router.state.location.search).toContain('sort.pr-ages=open%3Aasc');
  });

  it('sorts its oldest open pull requests by a column, kept in the address (F-080)', async () => {
    pullRequests();
    const { user, router } = renderApp('/pull-requests');

    const table = await screen.findByRole('table', { name: 'Oldest open pull requests' });
    const ids = () =>
      within(table)
        .getAllByRole('link')
        .map((link) => link.textContent.split(' ')[0]);
    expect(ids()).toEqual(['!17', '!21']);

    await user.click(within(table).getByRole('button', { name: 'Open for' }));

    expect(ids()).toEqual(['!21', '!17']);
    expect(router.state.location.search).toContain('sort.pr-oldest=age%3Aasc');
  });

  it('sorts its repositories by a column, kept in the address (F-080)', async () => {
    pullRequests();
    const { user, router } = renderApp('/pull-requests');

    const table = await screen.findByRole('table', { name: 'Pull requests by repository' });
    const names = () =>
      within(table)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getAllByRole('cell')[0]?.textContent);
    expect(names()).toEqual(['Platform-apiPlatform', 'Platform-webPlatform']);

    await user.click(within(table).getByRole('button', { name: 'Open' }));

    expect(names()).toEqual(['Platform-webPlatform', 'Platform-apiPlatform']);
    expect(router.state.location.search).toContain('sort.pr-repos=open%3Aasc');
  });

  it('keeps the window and the project and repository filters in the address', async () => {
    const requests = pullRequests();
    const { user, router } = renderApp('/pull-requests');

    await screen.findByRole('region', { name: 'Summary' });
    expect(requests.at(-1)?.searchParams.get('window')).toBe('7d');
    await user.click(screen.getByRole('button', { name: 'Last 30 days' }));
    await user.selectOptions(screen.getByLabelText('Project'), 'Platform');
    expect(
      within(screen.getByLabelText('Repository'))
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual(['All repositories', 'Platform-api', 'Platform-web']);
    await user.selectOptions(screen.getByLabelText('Repository'), 'Platform-web');

    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get('repository')).toBe('Platform-web');
    });
    expect(router.state.location.search).toBe('?window=30d&project=Platform&repository=Platform-web');

    await user.selectOptions(screen.getByLabelText('Project'), 'Payments');
    await waitFor(() => {
      expect(requests.at(-1)?.searchParams.get('project')).toBe('Payments');
    });
    expect(requests.at(-1)?.searchParams.has('repository')).toBe(false);
  });

  it('ignores a window in the address that the endpoint would refuse', async () => {
    const requests = pullRequests();
    renderApp('/pull-requests?window=24h');

    await screen.findByRole('region', { name: 'Summary' });
    expect(requests.at(-1)?.searchParams.get('window')).toBe('7d');
  });

  it('warns when the data is stale and still shows it', async () => {
    pullRequests(response({ freshness: [fresh('late', minutesAgo(40))] }));
    renderApp('/pull-requests');

    expect(await screen.findByText('Data as of 40 min ago. Collection is late.')).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'Summary' })).toBeInTheDocument();
  });

  it('has no serious accessibility violations with data', async () => {
    pullRequests();
    renderApp('/pull-requests');
    await screen.findByRole('table', { name: 'Oldest open pull requests' });

    const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
    expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
  });
});
