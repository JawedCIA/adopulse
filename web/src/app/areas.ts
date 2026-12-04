import {
  Activity,
  BellRing,
  Blocks,
  ClipboardList,
  FlaskConical,
  GitPullRequest,
  KeyRound,
  Layers,
  LayoutDashboard,
  ListOrdered,
  type LucideIcon,
  TrendingUp,
  OctagonAlert,
  Paperclip,
  Server,
  Settings,
  Users,
  Workflow,
} from 'lucide-react';

export type AreaGroup = 'Operations' | 'Insights' | 'Administration';

export type Area = {
  path: string;
  title: string;
  group: AreaGroup;
  icon: LucideIcon;
  /** One line under the page title. */
  summary: string;
  /** Empty state: what will appear here once data exists. */
  emptyDescription: string;
};

// The planned areas of the dashboard, in sidebar order. Each feature that fills an area
// replaces its empty page with the real view.
export const areas: Area[] = [
  {
    path: '/',
    title: 'Overview',
    group: 'Operations',
    icon: LayoutDashboard,
    summary: 'The state of your Azure DevOps platform at a glance.',
    emptyDescription:
      'Agent health, queue depth, running pipelines, and recent failures will be summarized here.',
  },
  {
    path: '/agents',
    title: 'Agents',
    group: 'Operations',
    icon: Server,
    summary: 'Agent health across every pool.',
    emptyDescription:
      'Agents will be listed here by pool, with their status, version, current job, and how long they have been offline.',
  },
  {
    path: '/queue',
    title: 'Queue',
    group: 'Operations',
    icon: ListOrdered,
    summary: 'Jobs waiting for an agent.',
    emptyDescription:
      'Queued jobs per pool and how long they wait (median and 95th percentile) will appear here.',
  },
  {
    path: '/pipelines',
    title: 'Pipelines',
    group: 'Operations',
    icon: Workflow,
    summary: 'Pipeline runs in progress.',
    emptyDescription:
      'Running pipelines will appear here with each stage’s progress, and runs taking far longer than usual will be flagged.',
  },
  {
    path: '/failures',
    title: 'Failures',
    group: 'Operations',
    icon: OctagonAlert,
    summary: 'Runs that failed recently.',
    emptyDescription:
      'Failed runs from the last day and week will appear here, with the stage and task that failed.',
  },
  {
    path: '/alerts',
    title: 'Alerts',
    group: 'Operations',
    icon: BellRing,
    summary: 'Alerts raised from the health of agents, queues, pipelines, and deployments.',
    emptyDescription: 'Open, acknowledged, and resolved alerts will appear here.',
  },
  {
    path: '/work-items',
    title: 'Work items',
    group: 'Insights',
    icon: ClipboardList,
    summary: 'Work item statistics per project.',
    emptyDescription: 'Counts of work items by type and state will appear here.',
  },
  {
    path: '/attachments',
    title: 'Attachments',
    group: 'Insights',
    icon: Paperclip,
    summary: 'Files recently attached to work items and test cases.',
    emptyDescription:
      'Files attached to work items and test cases in the last week and month will appear here.',
  },
  {
    path: '/tests',
    title: 'Tests',
    group: 'Insights',
    icon: FlaskConical,
    summary: 'Test results across pipelines.',
    emptyDescription: 'Test pass rates and flaky tests will appear here.',
  },
  {
    path: '/pull-requests',
    title: 'Pull requests',
    group: 'Insights',
    icon: GitPullRequest,
    summary: 'Pull request health across repositories.',
    emptyDescription: 'Open, aging, and recently completed pull requests will appear here.',
  },
  {
    path: '/trends',
    title: 'Trends',
    group: 'Insights',
    icon: TrendingUp,
    summary: 'DORA metrics and weekly trends of delivery.',
    emptyDescription:
      'Deployment frequency, change failure rate, time to restore, and weekly trends will appear here.',
  },
  {
    path: '/environments',
    title: 'Environments',
    group: 'Insights',
    icon: Layers,
    summary: 'Deployments to each environment, from Dev to Production.',
    emptyDescription: 'Deployments per environment, success rates, and the last deployment will appear here.',
  },
  {
    path: '/tasks',
    title: 'Tasks',
    group: 'Insights',
    icon: Blocks,
    summary: 'Which pipelines use which tasks, and at which versions.',
    emptyDescription:
      'Every task the pipelines use will appear here, with the pipelines using it and the versions in use.',
  },
  {
    path: '/usage',
    title: 'Usage',
    group: 'Insights',
    icon: Users,
    summary: 'Who uses Azure DevOps, and how much.',
    emptyDescription: 'Active users and usage trends will appear here, aggregated by default.',
  },
  {
    path: '/platform',
    title: 'Platform',
    group: 'Administration',
    icon: Activity,
    summary: 'Health of the Azure DevOps Server itself.',
    emptyDescription: 'Server health indicators will appear here.',
  },
  {
    path: '/access',
    title: 'Access',
    group: 'Administration',
    icon: KeyRound,
    summary: 'Who can reach which project, and through which group.',
    emptyDescription: "Project groups, their members, and each person's access will appear here.",
  },
  {
    path: '/settings',
    title: 'Settings',
    group: 'Administration',
    icon: Settings,
    summary: 'Connections and preferences.',
    emptyDescription: 'Connections to Azure DevOps Server or Services will be managed here.',
  },
];
