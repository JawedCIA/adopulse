/**
 * Every help tip's words (F-071), in one place so they stay consistent and are easy to review. Each entry names
 * what it explains (the button reads "About <name>") and says, in plain language, what the figure means and how it
 * is counted. Keep them true to the code: when a calculation changes, change its words here.
 */
export type HelpEntry = { name: string; text: string };

export const overviewHelp = {
  successRate: {
    name: 'Success rate (24 h)',
    text: 'Of the pipeline runs that finished in the last 24 hours, the share that succeeded. Failed and partially succeeded runs count against it; canceled runs are left out.',
  },
  p95Wait: {
    name: 'p95 wait (1 h)',
    text: '95% of the jobs that started in the last hour waited for an agent this long or less. When it rises, jobs are queuing because agents are busy or offline.',
  },
  agentUsage: {
    name: 'Agent usage',
    text: 'The share of online agents running a job right now. Close to 100% means new jobs will have to wait for an agent.',
  },
  failedRuns: {
    name: 'Failed runs (24 h)',
    text: 'Pipeline runs that failed or partially succeeded in the last 24 hours. Open Failures to see which ones and why.',
  },
  live: {
    name: 'Live',
    text: 'The last hour, one point a minute, from what AdoPulse has collected. It fills in while AdoPulse runs, so it is short right after a restart.',
  },
  activity: {
    name: 'Activity',
    text: 'Each minute: jobs queued for an agent; agents busy, idle, and offline; and pipeline runs in progress, on the left scale. The p95 wait, in minutes, uses the right scale.',
  },
  results: {
    name: 'Results per minute',
    text: 'Pipeline runs that finished each minute, stacked as succeeded and failed (failed includes partially succeeded). Canceled runs are left out.',
  },
  flow: {
    name: 'Platform flow',
    text: 'How work moves through your pipelines: jobs wait in the queue, agents pick them up, runs progress, and finish as results. The moving dots show how busy each link is.',
  },
  stageQueue: {
    name: 'Queue',
    text: 'Jobs waiting for an agent right now, and the p95 wait over the last hour.',
  },
  stageAgents: {
    name: 'Agents',
    text: 'Agents running a job right now, with the idle and offline agents across all pools.',
  },
  stageRunning: {
    name: 'Running',
    text: 'Pipeline runs in progress right now.',
  },
  stageResults: {
    name: 'Results',
    text: 'Runs that succeeded and failed in the last hour (failed includes partially succeeded).',
  },
  healthChecks: {
    name: 'Health checks',
    text: 'Quick checks with fixed thresholds. A check with a warning says what needs attention.',
  },
  checkIdleAgents: {
    name: 'Every pool has an idle online agent',
    text: 'Warns when a pool has no idle online agent, so a new job in that pool would have to wait.',
  },
  checkWaitP95: {
    name: 'p95 wait in the last hour under 5 minutes',
    text: 'Warns when the p95 wait over the last hour reaches 5 minutes, meaning at least 1 job in 20 waited that long or longer for an agent.',
  },
  checkFailedRuns: {
    name: 'No failed runs in the last hour',
    text: 'Warns when any pipeline run failed or partially succeeded in the last hour.',
  },
  checkCollector: {
    name: 'Every collector job ok',
    text: 'Warns when a collector job is late or failing, so some figures may be out of date. Jobs that do not apply to this account count as fine.',
  },
  systemLayer: {
    name: 'System layer',
    text: 'The Azure DevOps Server itself and delivery beyond pipelines: server health, production deployments, change failures, and pull requests.',
  },
  platform: {
    name: 'Platform',
    text: 'Whether the Azure DevOps Server answers and its services are healthy, from AdoPulse’s latest check. Open Platform for the details.',
  },
  productionDeployments: {
    name: 'Production deployments (7 days)',
    text: 'Deployments to environments in the Production tier that finished in the last 7 days; canceled and skipped ones are left out. Tiers come from environment names, and Admins can change them.',
  },
  changeFailureRate: {
    name: 'Change failure rate (30 days)',
    text: 'Of the runs of pipelines marked as deployments in the last 30 days, the share that failed or partially succeeded. Shown once an Admin marks which pipelines are deployments, in Trends.',
  },
  openPullRequests: {
    name: 'Open pull requests',
    text: 'Pull requests that are active right now, across the projects AdoPulse reads.',
  },
} satisfies Record<string, HelpEntry>;

/** The platform inventory band on the Overview (F-076). */
export const inventoryHelp = {
  collections: {
    name: 'Collections',
    text: 'The project collections this connection reads, and how many answered AdoPulse’s latest platform check.',
  },
  teamProjects: {
    name: 'Team projects',
    text: 'Team projects across every collection. Active means, in the last 6 months, at least the set number of commits across its Git repositories, or a pipeline run, or a work item change. Admins set the number in Settings.',
  },
  agents: {
    name: 'Agents',
    text: 'Agents across every pool, and how many are online now. On Azure DevOps Server, pools belong to the whole server, so each pool and agent counts once however many collections show it.',
  },
  pipelines: {
    name: 'Pipelines',
    text: 'Build and YAML pipeline definitions, and classic release pipelines, across every project.',
  },
  repositories: { name: 'Repositories', text: 'Git repositories across every project.' },
  workItems: {
    name: 'Work items',
    text: 'Work items of every type across every project, from the latest count.',
  },
  testCases: {
    name: 'Test cases',
    text: 'Work items of the Test Case type, recognised by its reference name, so a renamed type still counts.',
  },
  runs: {
    name: 'Pipeline runs (30 days)',
    text: 'Pipeline runs that finished in the last 30 days; canceled runs are left out. If AdoPulse started collecting less than 30 days ago, it says since when.',
  },
  pullRequests: {
    name: 'Pull requests merged (30 days)',
    text: 'Pull requests completed (merged) in the last 30 days.',
  },
  testRuns: {
    name: 'Test runs (30 days)',
    text: 'Automated test runs completed in the last 30 days, and the share of their tests that passed, not counting tests that do not apply.',
  },
  users: {
    name: 'Active users (30 days)',
    text: 'People who changed a work item, ran a pipeline, opened a pull request, or pushed code in the last 30 days, each counted once. Service accounts count as people.',
  },
  deployments: {
    name: 'Deployments (30 days)',
    text: 'Deployments to environments and classic release stages that finished in the last 30 days; canceled and skipped ones are left out.',
  },
} satisfies Record<string, HelpEntry>;

/** The health check tips by the check's id from the API. */
export const overviewCheckHelp: Partial<Record<string, HelpEntry>> = {
  idleAgents: overviewHelp.checkIdleAgents,
  waitP95: overviewHelp.checkWaitP95,
  failedRuns: overviewHelp.checkFailedRuns,
  collector: overviewHelp.checkCollector,
};
