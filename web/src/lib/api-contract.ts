// Compile-time contract between the API and the frontend (F-024).
//
// api-types.ts is generated from the API's OpenAPI document (npm run generate:api). Every zod schema the
// frontend uses at the API boundary is checked here against it: what the server sends must fit what the
// frontend expects, field by field. A field renamed or removed on the server, or a type changed, fails
// `tsc`. Extra server fields are allowed, so adding one never breaks the build. Where the frontend
// narrows a server string to a fixed set of values, the check compares it as a string; the zod schema
// still enforces the exact values at run time.

import type { z } from 'zod';

import type { attachmentsResponseSchema } from '@/features/attachments/api';
import type { platformHealthSchema } from '@/features/platform/api';
import type { usagePeopleSchema, usageSchema } from '@/features/usage/api';
import type { accessProjectsSchema, personAccessSchema, projectAccessSchema } from '@/features/access/api';
import type {
  alertRulesSchema,
  alertSettingsSchema,
  alertsSchema,
  alertTestResultSchema,
} from '@/features/alerts/api';
import type { environmentsSchema, environmentTiersSchema } from '@/features/environments/api';
import type { inventorySchema, overviewSchema, timelineSchema } from '@/features/overview/api';
import type { inventorySettingsSchema } from '@/features/settings/inventory-settings';
import type { deploymentPipelinesSchema, doraSchema, trendsSchema } from '@/features/trends/api';
import type { currentUserSchema } from '@/features/auth/current-user';
import type { collectorJobStatusSchema } from '@/features/collector/api';
import type {
  connectionProfileSchema,
  connectionSummarySchema,
  connectionTestResultSchema,
} from '@/features/connections/api';
import type { failedRunsResponseSchema } from '@/features/failures/api';
import type { agentsResponseSchema, allAgentsResponseSchema, poolsResponseSchema } from '@/features/ops/api';
import type { runningPipelinesResponseSchema } from '@/features/pipelines/api';
import type { workItemsResponseSchema } from '@/features/work-items/api';
import type { pullRequestsResponseSchema } from '@/features/pull-requests/api';
import type { queueResponseSchema, waitsResponseSchema } from '@/features/queue/api';
import type { testsResponseSchema } from '@/features/tests/api';

import type { components } from './api-types';

type Schemas = components['schemas'];

/** Literal unions (from z.enum) widened to their base type, recursively. */
type Widen<T> = T extends string
  ? string
  : T extends number
    ? number
    : T extends boolean
      ? boolean
      : T extends readonly (infer Item)[]
        ? Widen<Item>[]
        : T extends object
          ? { [Key in keyof T]: Widen<T[Key]> }
          : T;

/** The fields the frontend reads that the server does not send. */
type Missing<Expected, Sent> = Exclude<keyof Expected, keyof Sent>;

/** True when every field the frontend reads is sent, with a type that fits. */
type Fits<Expected, Sent> = [Missing<Expected, Sent>] extends [never]
  ? Pick<Sent, keyof Expected & keyof Sent> extends Widen<Expected>
    ? true
    : false
  : false;

type Assert<Check extends true> = Check;

export type ApiContract = [
  Assert<Fits<z.infer<typeof currentUserSchema>, Schemas['CurrentUser']>>,
  Assert<Fits<z.infer<typeof connectionSummarySchema>, Schemas['ConnectionSummary']>>,
  Assert<Fits<z.infer<typeof connectionProfileSchema>, Schemas['ConnectionResponse']>>,
  Assert<Fits<z.infer<typeof connectionTestResultSchema>, Schemas['ConnectionTestResponse']>>,
  Assert<Fits<z.infer<typeof collectorJobStatusSchema>, Schemas['CollectorJobStatus']>>,
  Assert<Fits<z.infer<typeof poolsResponseSchema>, Schemas['PoolsResponse']>>,
  Assert<Fits<z.infer<typeof agentsResponseSchema>, Schemas['AgentsResponse']>>,
  Assert<Fits<z.infer<typeof allAgentsResponseSchema>, Schemas['AllAgentsResponse']>>,
  Assert<Fits<z.infer<typeof queueResponseSchema>, Schemas['QueueResponse']>>,
  Assert<Fits<z.infer<typeof waitsResponseSchema>, Schemas['WaitsResponse']>>,
  Assert<Fits<z.infer<typeof runningPipelinesResponseSchema>, Schemas['RunningPipelinesResponse']>>,
  Assert<Fits<z.infer<typeof workItemsResponseSchema>, Schemas['WorkItemsResponse']>>,
  Assert<Fits<z.infer<typeof failedRunsResponseSchema>, Schemas['FailedRunsResponse']>>,
  Assert<Fits<z.infer<typeof testsResponseSchema>, Schemas['TestsResponse']>>,
  Assert<Fits<z.infer<typeof pullRequestsResponseSchema>, Schemas['PullRequestsResponse']>>,
  Assert<Fits<z.infer<typeof attachmentsResponseSchema>, Schemas['AttachmentsResponse']>>,
  Assert<Fits<z.infer<typeof platformHealthSchema>, Schemas['PlatformHealthResponse']>>,
  Assert<Fits<z.infer<typeof usageSchema>, Schemas['UsageResponse']>>,
  Assert<Fits<z.infer<typeof usagePeopleSchema>, Schemas['UsagePeopleResponse']>>,
  Assert<Fits<z.infer<typeof projectAccessSchema>, Schemas['ProjectAccessResponse']>>,
  Assert<Fits<z.infer<typeof personAccessSchema>, Schemas['PersonAccessResponse']>>,
  Assert<Fits<z.infer<typeof accessProjectsSchema>, Schemas['AccessProjectsResponse']>>,
  Assert<Fits<z.infer<typeof doraSchema>, Schemas['DoraResponse']>>,
  Assert<Fits<z.infer<typeof trendsSchema>, Schemas['TrendsResponse']>>,
  Assert<Fits<z.infer<typeof deploymentPipelinesSchema>, Schemas['DeploymentPipelinesResponse']>>,
  Assert<Fits<z.infer<typeof environmentsSchema>, Schemas['EnvironmentsResponse']>>,
  Assert<Fits<z.infer<typeof environmentTiersSchema>, Schemas['EnvironmentTiersResponse']>>,
  Assert<Fits<z.infer<typeof alertsSchema>, Schemas['AlertsResponse']>>,
  Assert<Fits<z.infer<typeof alertRulesSchema>, Schemas['AlertRulesResponse']>>,
  Assert<Fits<z.infer<typeof alertSettingsSchema>, Schemas['AlertSettingsResponse']>>,
  Assert<Fits<z.infer<typeof alertTestResultSchema>, Schemas['AlertTestResult']>>,
  Assert<Fits<z.infer<typeof overviewSchema>, Schemas['OverviewResponse']>>,
  Assert<Fits<z.infer<typeof timelineSchema>, Schemas['TimelineResponse']>>,
  Assert<Fits<z.infer<typeof inventorySchema>, Schemas['InventoryResponse']>>,
  Assert<Fits<z.infer<typeof inventorySettingsSchema>, Schemas['InventorySettingsResponse']>>,
];
