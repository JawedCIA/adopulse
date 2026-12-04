import { screen, waitFor, within } from '@testing-library/react';
import axe from 'axe-core';
import { delay, http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';

import type { CollectionFreshness } from '@/features/ops/api';
import { writeThemePreference, type ThemePreference } from '@/lib/preferences';
import { minutesAgo, problem, server, viewerUser } from '@/test/msw';
import { renderApp } from '@/test/render-app';

import type { TasksResponse, TaskUsageRow } from './api';

const connectionId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';
const nuGet = 'a0f00001-0000-4000-8000-000000000001';
const dotNet = 'a0f00002-0000-4000-8000-000000000002';
const vsTest = 'a0f00003-0000-4000-8000-000000000003';

function fresh(
  collectorState: CollectionFreshness['collectorState'] = 'ok',
  asOf: string | null = minutesAgo(0),
  collection = 'DefaultCollection',
): CollectionFreshness {
  return { collection, asOf, collectorState };
}

function response(overrides: Partial<TasksResponse> = {}): TasksResponse {
  return {
    connectionId,
    freshness: [fresh()],
    retentionDays: 90,
    pipelineCount: 3,
    tasks: [
      {
        taskId: nuGet,
        name: 'NuGetCommand',
        pipelines: 3,
        versions: [
          { major: '2', pipelines: 2 },
          { major: '1', pipelines: 1 },
        ],
        lastSeen: minutesAgo(30),
      },
      {
        taskId: dotNet,
        name: 'DotNetCoreCLI',
        pipelines: 2,
        versions: [{ major: '2', pipelines: 2 }],
        lastSeen: minutesAgo(90),
      },
      {
        taskId: vsTest,
        name: 'VSTest',
        pipelines: 1,
        versions: [{ major: '2', pipelines: 1 }],
        lastSeen: minutesAgo(10),
      },
    ],
    pipelines: [
      { collection: 'DefaultCollection', project: 'Platform', definitionId: 7, pipelineName: 'Platform CI' },
      { collection: 'DefaultCollection', project: 'Web', definitionId: 9, pipelineName: 'Web CI' },
      { collection: 'DefaultCollection', project: 'Web', definitionId: 12, pipelineName: 'Web Nightly' },
    ],
    ...overrides,
  };
}

function row(definitionId: number, taskName: string, overrides: Partial<TaskUsageRow> = {}): TaskUsageRow {
  return {
    collection: 'DefaultCollection',
    project: 'Platform',
    definitionId,
    pipelineName: `Pipeline ${String(definitionId)}`,
    taskId: nuGet,
    taskName,
    taskVersion: '2.247.1',
    buildId: definitionId * 100,
    buildNumber: `20261204.${String(definitionId)}`,
    finishTime: minutesAgo(30),
    runUrl: `https://ado.example.local/tfs/DefaultCollection/Platform/_build/results?buildId=${String(definitionId * 100)}`,
    ...overrides,
  };
}

/** One connection with the given tasks; usage answers from the function. Returns the usage URLs requested. */
function tasks(
  body: TasksResponse = response(),
  usage: (url: URL) => { rows: TaskUsageRow[]; nextCursor: string | null } = () => ({
    rows: [],
    nextCursor: null,
  }),
  collections = ['DefaultCollection'],
) {
  const requests: URL[] = [];
  server.use(
    http.get('*/api/connections', () =>
      HttpResponse.json([{ id: connectionId, name: 'Prod ADO', collections }]),
    ),
    http.get('*/api/ops/tasks', () => HttpResponse.json(body)),
    http.get('*/api/ops/tasks/usage', ({ request }) => {
      const url = new URL(request.url);
      requests.push(url);
      return HttpResponse.json({ connectionId, ...usage(url) });
    }),
  );
  return requests;
}

function taskTable() {
  return screen.getByRole('table', { name: 'Every task the pipelines use' });
}

function taskNames() {
  return within(taskTable())
    .getAllByRole('rowheader')
    .map((cell) => cell.textContent);
}

describe('tasks page (F-085)', () => {
  it('asks Admins to add a connection when there is none', async () => {
    renderApp('/tasks');

    expect(await screen.findByText('No Azure DevOps connection yet')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Add a connection in Settings' })).toHaveAttribute(
      'href',
      '/settings',
    );
  });

  it('tells other users to ask an administrator for a connection', async () => {
    server.use(http.get('*/api/me', () => HttpResponse.json(viewerUser)));
    renderApp('/tasks');

    expect(
      await screen.findByText('Ask an administrator to add a connection to Azure DevOps.'),
    ).toBeInTheDocument();
  });

  it('shows a loading state while the tasks load', async () => {
    tasks();
    server.use(
      http.get('*/api/ops/tasks', async () => {
        await delay('infinite');
        return HttpResponse.json({});
      }),
    );
    renderApp('/tasks');

    expect(await screen.findByRole('status', { name: 'Loading tasks' })).toBeInTheDocument();
  });

  it('offers a retry when the tasks fail to load', async () => {
    let calls = 0;
    tasks();
    server.use(
      http.get('*/api/ops/tasks', () => {
        calls += 1;
        return calls === 1 ? problem(500, 'Server error') : HttpResponse.json(response());
      }),
    );
    const { user } = renderApp('/tasks');

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Tasks could not be loaded.');
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));
    expect(await screen.findByRole('table', { name: 'Every task the pipelines use' })).toBeInTheDocument();
  });

  it('says when the tasks have not been collected yet', async () => {
    tasks(response({ freshness: [fresh('never', null)], tasks: [], pipelines: [], pipelineCount: 0 }));
    renderApp('/tasks');

    expect(await within(screen.getByRole('main')).findByText('Not collected yet')).toBeInTheDocument();
  });

  it('says when no pipeline has a run with tasks, and what is covered', async () => {
    tasks(response({ tasks: [], pipelines: [], pipelineCount: 0, retentionDays: 30 }));
    renderApp('/tasks');

    expect(await screen.findByText('No tasks found')).toBeInTheDocument();
    expect(
      screen.getByText(/Pipelines without a completed run in that time are not listed\./),
    ).toHaveTextContent('last 30 days');
  });

  it('lists every task with its pipelines, versions in use, and when it was last seen, and says what is covered', async () => {
    tasks();
    renderApp('/tasks');

    await screen.findByRole('table', { name: 'Every task the pipelines use' });
    expect(taskNames()).toEqual(['NuGetCommand', 'DotNetCoreCLI', 'VSTest']);
    const nuGetRow = within(taskTable()).getByRole('row', { name: /NuGetCommand/ });
    expect(nuGetRow).toHaveTextContent('3');
    expect(nuGetRow).toHaveTextContent('v2 (2), v1 (1)');
    expect(nuGetRow).toHaveTextContent('30 min ago');
    expect(
      screen.getByText(
        "3 tasks in 3 pipelines. From each pipeline's latest successful run in the last 90 days, or its latest failed run when none succeeded. Pipelines without a completed run in that time are not listed.",
      ),
    ).toBeInTheDocument();
  });

  it('sorts the tasks by a column and keeps the sort in the address (F-080)', async () => {
    tasks();
    const { user, router } = renderApp('/tasks');
    await screen.findByRole('table', { name: 'Every task the pipelines use' });

    await user.click(within(taskTable()).getByRole('button', { name: /Last seen/ }));

    // Oldest first on the first press.
    expect(taskNames()).toEqual(['DotNetCoreCLI', 'NuGetCommand', 'VSTest']);
    expect(router.state.location.search).toContain('sort.tasks=lastSeen');
  });

  it('lists the pipelines of a chosen task with their versions and a safe link to the run read, and keeps it in the address', async () => {
    const requests = tasks(response(), () => ({
      rows: [
        row(7, 'NuGetCommand', { pipelineName: 'Platform CI' }),
        row(9, 'NuGetCommand', { pipelineName: 'Web CI', project: 'Web', taskVersion: '1.238.0' }),
      ],
      nextCursor: null,
    }));
    const { user, router } = renderApp('/tasks');
    await screen.findByRole('table', { name: 'Every task the pipelines use' });

    await user.click(within(taskTable()).getByRole('button', { name: 'NuGetCommand' }));

    const panel = await screen.findByRole('table', { name: 'Pipelines using NuGetCommand' });
    expect(
      within(panel)
        .getAllByRole('rowheader')
        .map((cell) => cell.textContent),
    ).toEqual(['Platform CI', 'Web CI']);
    expect(within(panel).getByRole('row', { name: /Web CI/ })).toHaveTextContent('1.238.0');
    const link = within(panel).getByRole('link', { name: /20261204\.7/ });
    expect(link).toHaveAttribute(
      'href',
      'https://ado.example.local/tfs/DefaultCollection/Platform/_build/results?buildId=700',
    );
    expect(link).toHaveAttribute('target', '_blank');
    expect(link).toHaveAttribute('rel', 'noopener noreferrer');
    expect(within(taskTable()).getByRole('button', { name: 'NuGetCommand' })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    expect(requests.at(-1)?.searchParams.get('taskId')).toBe(nuGet);
    expect(router.state.location.search).toBe(`?task=${nuGet}`);

    await user.click(screen.getByRole('button', { name: 'Close Pipelines using NuGetCommand' }));
    expect(screen.queryByRole('table', { name: 'Pipelines using NuGetCommand' })).not.toBeInTheDocument();
  });

  it('lists the tasks of a pipeline chosen in the picker, from the address too', async () => {
    const requests = tasks(response(), () => ({
      rows: [row(9, 'DotNetCoreCLI'), row(9, 'NuGetCommand'), row(9, 'VSTest', { taskVersion: '2.247.2' })],
      nextCursor: null,
    }));
    const { user, router } = renderApp('/tasks');
    await screen.findByRole('table', { name: 'Every task the pipelines use' });

    await user.selectOptions(screen.getByRole('combobox', { name: 'Pipeline' }), 'Web / Web CI');

    const panel = await screen.findByRole('table', { name: 'Tasks in Web CI' });
    expect(
      within(panel)
        .getAllByRole('rowheader')
        .map((cell) => cell.textContent),
    ).toEqual(['DotNetCoreCLI', 'NuGetCommand', 'VSTest']);
    expect(requests.at(-1)?.searchParams.get('definitionId')).toBe('9');
    expect(router.state.location.search).toBe('?pipeline=9');
  });

  it('ignores a task or pipeline in the address that is not in the list', async () => {
    const requests = tasks();
    renderApp(`/tasks?task=${'b'.repeat(8)}-0000-4000-8000-000000000000&pipeline=999`);
    await screen.findByRole('table', { name: 'Every task the pipelines use' });

    expect(screen.queryByRole('table', { name: /Pipelines using|Tasks in/ })).not.toBeInTheDocument();
    expect(requests).toHaveLength(0);
  });

  it('loads more pipelines of a task page by page with the cursor', async () => {
    tasks(response(), (url) =>
      url.searchParams.get('cursor') === 'page-2'
        ? { rows: [row(12, 'NuGetCommand', { pipelineName: 'Web Nightly' })], nextCursor: null }
        : { rows: [row(7, 'NuGetCommand', { pipelineName: 'Platform CI' })], nextCursor: 'page-2' },
    );
    const { user } = renderApp(`/tasks?task=${nuGet}`);
    const panel = await screen.findByRole('table', { name: 'Pipelines using NuGetCommand' });

    await user.click(screen.getByRole('button', { name: 'Load more' }));

    await waitFor(() => {
      expect(within(panel).getAllByRole('rowheader')).toHaveLength(2);
    });
    expect(screen.queryByRole('button', { name: 'Load more' })).not.toBeInTheDocument();
  });

  it('shows the collection of each pipeline in the picker while it shows several, and picks it too', async () => {
    tasks(
      response({
        freshness: [fresh(), fresh('ok', minutesAgo(0), 'Archive')],
        pipelines: [
          { collection: 'Archive', project: 'Legacy', definitionId: 3, pipelineName: 'Legacy CI' },
          { collection: 'DefaultCollection', project: 'Web', definitionId: 9, pipelineName: 'Web CI' },
        ],
      }),
      () => ({ rows: [row(3, 'NuGetCommand', { collection: 'Archive' })], nextCursor: null }),
      ['DefaultCollection', 'Archive'],
    );
    const { user, router } = renderApp('/tasks');
    await screen.findByRole('table', { name: 'Every task the pipelines use' });

    await user.selectOptions(
      screen.getByRole('combobox', { name: 'Pipeline' }),
      'Legacy / Legacy CI (Archive)',
    );

    await waitFor(() => {
      expect(new URLSearchParams(router.state.location.search).get('collection')).toBe('Archive');
    });
    expect(new URLSearchParams(router.state.location.search).get('pipeline')).toBe('3');
  });

  it('shows an error with a retry when a task’s pipelines fail to load', async () => {
    let calls = 0;
    tasks(response(), () => ({ rows: [row(7, 'NuGetCommand')], nextCursor: null }));
    server.use(
      http.get('*/api/ops/tasks/usage', () => {
        calls += 1;
        return calls === 1
          ? problem(500, 'Server error')
          : HttpResponse.json({ connectionId, rows: [row(7, 'NuGetCommand')], nextCursor: null });
      }),
    );
    const { user } = renderApp(`/tasks?task=${nuGet}`);

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Pipelines using NuGetCommand could not be loaded.');
    await user.click(within(alert).getByRole('button', { name: 'Try again' }));
    expect(await screen.findByRole('table', { name: 'Pipelines using NuGetCommand' })).toBeInTheDocument();
  });

  it('renders names as text, never as markup', async () => {
    tasks(
      response({
        tasks: [
          {
            taskId: nuGet,
            name: '<img src=x onerror=alert(1)>',
            pipelines: 1,
            versions: [{ major: '1', pipelines: 1 }],
            lastSeen: minutesAgo(5),
          },
        ],
      }),
    );
    renderApp('/tasks');

    expect(await screen.findByRole('button', { name: '<img src=x onerror=alert(1)>' })).toBeInTheDocument();
    expect(document.querySelector('img[src="x"]')).toBeNull();
  });

  it('warns when the data is stale and still shows it', async () => {
    tasks(response({ freshness: [fresh('late', minutesAgo(40))] }));
    renderApp('/tasks');

    expect(await screen.findByText('Data as of 40 min ago. Collection is late.')).toBeInTheDocument();
    expect(screen.getByRole('table', { name: 'Every task the pipelines use' })).toBeInTheDocument();
  });

  it.each<ThemePreference>(['light', 'dark'])(
    'has no serious accessibility violations with a task and a pipeline chosen in the %s theme',
    async (theme) => {
      writeThemePreference(theme);
      tasks(response(), (url) => ({
        rows: url.searchParams.has('taskId') ? [row(7, 'NuGetCommand')] : [row(9, 'VSTest')],
        nextCursor: 'more',
      }));
      renderApp(`/tasks?task=${nuGet}&pipeline=9`);
      await screen.findByRole('table', { name: 'Pipelines using NuGetCommand' });
      await screen.findByRole('table', { name: 'Tasks in Web CI' });

      const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
      expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
    },
  );
});
