# Mock Azure DevOps Server

`src/AdoPulse.MockAdo` is a fake Azure DevOps Server 2022 that behaves like the real one closely enough that the rest of the app can't tell the difference. It lets us build and test everything without access to a real server, then switch by changing a base URL.

It is not a static JSON server. A simulation engine keeps agents, queues, builds, and work items moving over time, so live views, charts, and edge cases get exercised.

## Source of truth for shapes

Response shapes come from Microsoft's published REST reference, not from memory:

1. **REST reference on Microsoft Learn** with the version selector set to Azure DevOps Server 2022 (`?view=azure-devops-server-rest-7.0`): endpoints, parameters, definitions, enum values, and sample responses. This is the primary source.
2. **Contract fixtures** in `tests/fixtures/ado-7.0/`: each Learn definition the mock serves, transcribed as property names, JSON types, and enum values, with its source page. Contract tests check every response against them.
3. **Service hooks event reference** on Microsoft Learn for webhook payloads.

The `MicrosoftDocs/vsts-rest-api-specs` OpenAPI repository this file used to name no longer exists on GitHub (checked 2026-11-14). Pages used while building can be saved to the gitignored `specs/` folder for reference.

Every mock DTO and every client DTO carries a comment naming its source, for example:

```csharp
// Source: Microsoft Learn, Agents - List, api-version 7.0, definition TaskAgent
// https://learn.microsoft.com/en-us/rest/api/azure/devops/distributedtask/agents/list?view=azure-devops-server-rest-7.0
```

If the spec and the docs disagree, or neither covers a case, do not guess. Note it in the "Open questions" section at the end of this file and ask.

## Protocol conventions (all endpoints)

| Behavior | Rule |
|---|---|
| Routing | `/{collection}/_apis/...` and `/{collection}/{project}/_apis/...`; project may be name or GUID |
| api-version | Required on every request. Accept `7.0` (and `7.0-preview.N` where the spec marks the route preview). Anything else gets a 400 with an ADO-style error |
| List envelope | `{ "count": <n>, "value": [ ... ] }` |
| Paging | Server returns header `x-ms-continuationtoken` when more data exists; client passes `continuationToken=` on the next call. `$top` caps page size |
| Auth | 401 without credentials. Basic auth where the password is a configured PAT (username ignored, like ADO). Optional Negotiate in Development |
| JSON | camelCase properties, enums as camelCase strings (`inProgress`, `succeeded`), dates ISO 8601 UTC |
| Nulls | Optional fields are present with `null` or omitted exactly as the spec shows; follow the spec per field |
| Errors | JSON body with `$id`, `innerException`, `message`, `typeName`, `typeKey`, `errorCode`, `eventId`, and the matching HTTP status |
| URLs in responses | `url` and `_links` fields point back at the mock's own base URL |

The exact `typeKey` and message for each error case (missing api-version, unknown project, WIQL over limit) should be taken from the docs where shown. Where docs don't show them, use a clear placeholder message and list the case under Open questions so it gets checked during the validation sprint inside the real network.

## Running the mock (F-010)

| Setting | Meaning |
|---|---|
| `MockAdo:Pat` | Required. The PAT clients send as the Basic auth password (username ignored). At least 16 characters. Never committed: set it with the `MockAdo__Pat` environment variable. The mock refuses to start without it. |
| `MockAdo:AdminKey` | Required. Key for the `/_mock` control endpoints, sent in the `X-Mock-Admin-Key` header. At least 16 characters, never committed (`MockAdo__AdminKey`). A PAT never opens control endpoints, and the admin key never opens ADO routes. It must differ from the PAT, or the mock refuses to start. |
| `MockAdo:Scenario` | Scenario loaded at startup, by name: `default` (the default), `large`, or `chaos`. |

`GET /healthz` is the only anonymous route, for container health checks. Every other route needs the PAT.

Collections come from the loaded scenario (since F-012), matched case-insensitively; switching scenarios switches them. Project-scoped routes resolve `{project}` by name (case-insensitive) or id.

## Endpoints, phase 1

### Core

- `GET {collection}/_apis/projects` with `$top`, `continuationToken`, `stateFilter` (a scenario's `pendingProjects` are listed only for their own state or `all`, F-051)
- `GET {collection}/_apis/identities` (F-052): Identities - Read Identities with `searchFilter` (`AccountName` as `DOMAIN\account`, `DisplayName`, `MailAddress`, `General`, `LocalGroupName` for Azure DevOps groups only) and `filterValue`, or `descriptors`, or `identityIds`, and `queryMembership` (`None` by default, `Direct`, `Expanded`, `ExpandedUp`, `ExpandedDown`); identities come from `Simulation/IdentityCatalog.cs`: the 12 mock users, three AD groups (`MOCK\App-Devs` with users 1 to 6 and `MOCK\Leads`, `MOCK\Ops` with users 7 to 9, `MOCK\Leads` with users 10 to 12), each project's Readers, Contributors, Project Administrators, Build Administrators, a team group, and Project Valid Users, a custom Release Approvers group in the first project, and the collection's Project Collection Administrators and Valid Users.
- `GET {collection}/_apis/projects/{projectId}/teams` and `.../teams/{teamId}/members` (F-052): Teams - Get Teams (one team per project, its id the team group's) and Get Team Members (two users, the first the team admin), project and team by id or name; an unknown team is a placeholder 404 (`PlaceholderTeamNotFound`).

### Distributed task (agents and queues)

- `GET {collection}/_apis/distributedtask/pools`
- `GET {collection}/_apis/distributedtask/pools/{poolId}/agents`
  with `includeCapabilities`, `includeAssignedRequest`, `includeLastCompletedRequest`, `agentName`
- `GET {collection}/_apis/distributedtask/pools/{poolId}/jobrequests` (not documented on Learn for 7.0; implemented by decision in F-012 with no parameters beyond api-version; see Open questions)

F-012 implements these. The pool list honors `poolName` (case-insensitive) and `poolType`; `actionFilter` and `properties` are accepted and ignored. Agents honor `agentName` and the three `include...` flags (only `true` turns one on); `demands` and `propertyFilters` are ignored. Pools, agents, and job requests are not paged. Job requests list the pool's queued, running, and 100 most recent finished jobs, in request-id order. Properties without a value are omitted, never written as null.

Key agent fields: `id`, `name`, `version`, `osDescription`, `enabled`, `status` (`online`, `offline`), `provisioningState`, `createdOn`, `statusChangedOn`, `assignedRequest`, `lastCompletedRequest`. Key job request fields: `requestId`, `queueTime`, `assignTime`, `receiveTime`, `finishTime`, `result`, `planType`, `definition`, `owner`, `reservedAgent`, `poolId`. The spec is authoritative for the full list.

### Build

- `GET {collection}/{project}/_apis/build/definitions`
- `GET {collection}/{project}/_apis/build/builds`
  with `definitions`, `statusFilter`, `resultFilter`, `minTime`, `maxTime`, `$top`, `continuationToken`, `queryOrder`
- `GET {collection}/{project}/_apis/build/builds/{buildId}`
- `GET {collection}/{project}/_apis/build/builds/{buildId}/timeline` (and `.../timeline/{timelineId}`)

Build `status`: `notStarted`, `inProgress`, `cancelling`, `postponed`, `completed`.
Build `result`: `succeeded`, `partiallySucceeded`, `failed`, `canceled` (null until completed).
Timeline record `type`: `Stage`, `Phase`, `Job`, `Task`, linked through `parentId`.
Timeline record `state`: `pending`, `inProgress`, `completed`.

F-013 implements these. Every build is the build-side view of exactly one agent job: the build's `id`, `buildNumber`, `definition`, `project`, `queueTime`, and `orchestrationPlan.planId` equal the job request's `owner.id`, `owner.name`, `definition`, `scopeId`, `queueTime`, and `planId`; `startTime` is the job's `assignTime` and `finishTime` its `finishTime`. A build is `notStarted` while its job is queued, `inProgress` while it runs, and `completed` when it finishes, with `result` from the job (`succeededWithIssues` becomes `partiallySucceeded`, and an `abandoned` job fails its build). `startTime`, `finishTime`, and `result` are omitted until the build reaches them, like every property without a value.

- Definitions honor `definitionIds`, `name` (case-insensitive, `*` matches any run of characters), `queryOrder` (`definitionNameAscending` and `definitionNameDescending` sort by name; `none` and the `lastModified` orders use id order, since definitions have no edit history), `$top`, and `continuationToken` (offset paging as for projects). `builtAfter`, `notBuiltAfter`, `includeAllProperties`, `includeLatestBuilds`, `minMetricsTime`, `path`, `processType`, `repositoryId`, `repositoryType`, `taskIdFilter`, and `yamlFilename` are accepted and ignored.
- Builds honor `definitions`, `buildIds`, `statusFilter`, `resultFilter`, `minTime`, `maxTime`, `queryOrder`, `$top`, and `continuationToken`. The default order is `queueTimeDescending`, and a page holds at most 1,000 builds unless `$top` says fewer. `minTime` (inclusive) and `maxTime` (exclusive) apply to the time the order uses: queue time, start time, or finish time, as the reference describes; a build without that time is left out when either is given. Under a start or finish time order, builds without that time come after the others, by id. The continuation token is opaque and names the last build returned, so builds that arrive between pages do not shift or repeat a page. `statusFilter=all` matches every build; `none`, `cancelling`, `postponed`, and `resultFilter=none` are valid but match nothing, since the simulation never produces them. `branchName`, `buildNumber`, `deletedFilter`, `maxBuildsPerDefinition`, `properties`, `queues`, `reasonFilter`, `repositoryId`, `repositoryType`, `requestedFor`, and `tagFilters` are accepted and ignored.
- Get build returns one build of the project (`propertyFilters` is ignored); an unknown or non-numeric id, or a build of another project, is a 404.
- The timeline is computed on each request from the build and the current simulated time. One `Stage` holds one `Phase`, which holds one `Job` (its id is the job request's `jobId`, `workerName` the agent), which holds seven `Task` records (Initialize job, Checkout, Restore, Build, Test, Publish artifacts, Finalize Job). The tasks share the job's run time; a running build shows completed tasks, the one in progress, and pending ones; a failed or canceled build stops at one of the four middle tasks (result `failed` with `errorCount` 1 and an error issue, or `canceled`) and the tasks after it are `completed` with result `skipped` and no times; a partially succeeded build has one middle task `succeededWithIssues` with `warningCount` 1 and a warning issue; an abandoned build's running task is `abandoned` at the moment the agent went away. Stage, Phase, and Job carry the build's state and the job's TaskResult. The timeline `id` is the plan id; `.../timeline/{timelineId}` with any other id is a 404. `changeId` and `planId` are accepted and ignored.
- History: each collection's `historicalBuilds` are generated at load as completed builds with the lowest build ids, arriving at the collection's `buildsPerHour` (across 24 hours when that is 0) and all finished before the simulation starts. They have no job request. They draw from their own random sequence, so adding history never changes the live simulation.
- Storage: completed builds are kept in an immutable sorted map per collection, so a step that finishes a build costs O(log n); queued and running builds are read from the pools' jobs. Limitation: pools trim finished jobs to the 100 most recent before `BuildStep` runs, so if more than 100 jobs of one pool finished within a single step, the oldest of them would not become builds. That needs more than 100 agents of one pool finishing in the same step; with the shipped scenarios' 5-second steps it is practically impossible, but a long `stepSeconds` with a pool of more than 100 agents could hit it. The large scenario (50,000 historical builds) loads and advances a full week, with builds, within the 60-second budget.

### Work items

- `POST {collection}/{project}/_apis/wit/wiql` (also `POST {collection}/_apis/wit/wiql`, without `@project`) with `$top` and `timePrecision`
- `GET {collection}/_apis/wit/workitems?ids=...&fields=...&$expand=relations` (max 200 IDs) with `errorPolicy` and `asOf`
- `GET {collection}/_apis/wit/workitems/{id}/updates` with `$top` and `$skip`
- `GET {collection}/_apis/wit/attachments/{id}` (F-045): Attachments - Get, the attachment's content as `application/octet-stream` (Learn, api-version 7.0; `fileName` and `download` are accepted and ignored)
- `GET {collection}/{project}/_apis/wit/workitemtypes` (F-040): the project's work item types, each with its states and their categories
- `GET {collection}/{project}/_apis/wit/workitemtypes/{type}/states` (F-040): one type's states with name, color, and category; the type name matches ignoring case

Supported WIQL subset (anything else returns a clear 400):

```
SELECT <field> [, <field> ...] FROM WorkItems
[WHERE <condition> [AND <condition> ...]]
[ORDER BY <field> [ASC|DESC] [, <field> [ASC|DESC] ...]]
```

Conditions on `System.TeamProject`, `System.WorkItemType`, `System.State`, `System.CreatedDate`, `System.ChangedDate`, `System.AttachedFileCount`, and `System.Id`, with operators `=`, `<>`, `>`, `>=`, `<`, `<=`, `IN`, and the macros `@project`, `@today`, `@today - N`. SELECT and ORDER BY also take `System.Title`. Results over 20,000 return the ADO-style error.

Attachments appear as relations with `rel: "AttachedFile"` and `attributes.resourceCreatedDate`, and as relation additions in work item updates.

F-014 implements these. Sources: Learn's Wiql - Query By Wiql, Work Items - List, and Updates - List (api-version 7.0), the WIQL syntax reference, and the work tracking limits page (20,000 query results, 32,000-character queries).

- **WIQL parsing** (`Wiql/WiqlParser.cs`) treats the query as untrusted input and only ever parses it; anything outside the subset is a 400 (`PlaceholderWiqlNotSupported`) whose message says what and where (character position). Keywords ignore case, as WIQL does. Fields are reference names, in brackets or bare; friendly names like `[State]` are refused. Strings take single or double quotes, and a quote inside is doubled. Dates are quoted ISO 8601 (`'2026-01-31'`, `'2026-01-31T13:45:00Z'`, an offset, or a space instead of `T`); a date without a zone is UTC, because the mock's "local time" is UTC. Refused with a reason: `OR`, `NOT`, parentheses, `EVER`, `CONTAINS`, `UNDER`, `ASOF`, `FROM WorkItemLinks`, `@today + N` and every other macro, locale date formats, a value of the wrong type, and queries over 32,000 characters. The body must be a JSON object with a string `query` property (at most 256 KB); anything else is a 400 (`PlaceholderInvalidParameter`).
- **WIQL results** (`Wiql/WiqlEvaluator.cs`): string comparisons ignore case. `@today` is midnight UTC of the simulated day and `@today - N` goes N days back. Without `timePrecision=true`, dates compare by UTC day, and a literal with a time of day is refused; with it, dates compare to the tick. Posting to a project route does not filter by project: the query needs `[System.TeamProject] = @project` (or a name), as in WIQL. Results come in id order unless ORDER BY says otherwise, and ties go by id. `$top` caps the results; when more than 20,000 would be returned the request fails with `PlaceholderWiqlTooManyResults`, so a client splits the query (for example by created-date ranges). The response is `queryType: "flat"`, `queryResultType: "workItem"`, `asOf` (simulated now), `columns`, `sortColumns` (empty without ORDER BY), and `workItems`.
- **Work items** (`Routes/WorkItemRoutes.cs`): `ids` is required, at most 200 (`PlaceholderTooManyWorkItemIds` above that), returned in the requested order. Without `fields` the fields are those of the Learn sample (`System.AreaPath`, `System.TeamProject`, `System.IterationPath`, `System.WorkItemType`, `System.State`, `System.CreatedDate`, `System.ChangedDate`, `System.Title`); `$expand=fields` or `all` returns all eleven the mock knows (adding `System.Id`, `System.Rev`, `System.AttachedFileCount`); `fields=` returns exactly the fields named. `$expand=relations` or `all` adds `relations`, `links` or `all` adds `_links` (`self`, `workItemUpdates`). An unknown id fails the request with `PlaceholderWorkItemNotFound` (404), or is left out with `errorPolicy=omit`. `asOf` returns each item as it was then (and treats items created later as unknown). Area and iteration path are the project name.
- **Attachments**: relations with `rel: "AttachedFile"`, `url` `{base}/{collection}/_apis/wit/attachments/{guid}`, and the attributes of the Learn samples: `authorizedDate` (when it was attached), `id`, `resourceCreatedDate` (uploaded 1 to 120 seconds earlier), `resourceModifiedDate` (up to 90 days before that), `revisedDate` (`9999-01-01T00:00:00Z`), `resourceSize` (1 KB to 4 MB, the default maximum on Azure DevOps Server), and `name`.
- **Attachment content** (F-045, `Simulation/AttachmentContent.cs`): made on request from the attachment's name and id, never stored. Its first bytes fit the name (a PNG signature for `.png`, `%PDF-` for `.pdf`, a ZIP signature for `.xlsx` and `.zip`, text for the rest), except for about 3% of files, chosen by id, that are deliberately disguised: a Windows executable (`MZ`) named `.txt`, `.log`, or `.trx`, or a ZIP archive named `.png` or `.pdf`. At most 64 KB is served, whatever the attachment's `resourceSize`.
- **Updates**: one per revision, `id` counting from 1, with `rev`, `revisedBy` (`displayName`, `url`, `id`, `uniqueName`), and `revisedDate`, the date the next revision replaced it (`9999-01-01T00:00:00Z` for the latest), as in the Learn sample. The first update sets `System.Id`, `System.Rev`, `System.WorkItemType`, `System.State`, `System.CreatedDate`, `System.ChangedDate`, `System.TeamProject`, `System.AreaPath`, `System.IterationPath`, `System.Title`, `System.AuthorizedDate`, and `System.RevisedDate` (`newValue` only); later ones change `System.Rev`, `System.AuthorizedDate`, `System.RevisedDate`, and `System.ChangedDate` (`oldValue` and `newValue`), plus `System.State` when the state moves. An update that attaches a file has it under `relations.added`. Unknown or non-numeric ids are a 404.

Simulation (F-014): when a scenario loads, `WorkItemSeeder` creates `workItems.count` work items per collection over the past two years, ids rising with creation time. Projects are weighted 1, 1/2, 1/3, ... so the first project holds the most (in `large`, about 24,000 of 70,000 are in Platform, so a whole-project query exceeds 20,000 and must be split). Types and states follow the Agile process in `WorkItemProcess`: Task 35%, Bug 20%, User Story 20%, Test Case 12%, Feature 8%, Epic 5%, most of each closed (for example Bug: New 15%, Active 20%, Resolved 10%, Closed 55%). Each item gets the history that leads to its state (created in the first state, then one revision per step forward, or straight to Removed), plus one to three attachment revisions for a share `attachmentRate` of items, all within 90 days of creation. Then, every step, `WorkItemStep` creates work items at `workItems.createdPerHour` (default 6) and makes `workItems.changesPerHour` (default 30) changes to the newest fifth of items (at least 50): each change attaches a file with chance `attachmentRate`, or moves the item one state forward (nothing for a finished item). Work items draw from their own random streams derived from the seed (and step number), so they are deterministic and do not shift the agent, job, or build sequences.

### Git

- `GET {collection}/{project}/_apis/git/repositories` (F-043): the project's repositories
- `GET {collection}/{project}/_apis/git/pullrequests/{pullRequestId}` (F-043): Get Pull Request By Id, a single GitPullRequest; an unknown id, or one of another project, is a placeholder 404 (`PlaceholderPullRequestNotFound`: Learn states no status for it)
- `GET {collection}/{project}/_apis/git/pullrequests` (F-043): Get Pull Requests By Project with `searchCriteria.status` (`active` by default; `completed`, `abandoned`, `all`; `notSet` matches nothing), `$top`, and `$skip`
- `GET {collection}/{project}/_apis/git/repositories/{repositoryId}/pushes` (F-050): Pushes - List, newest first, for a repository by id or name, with `searchCriteria.fromDate`, `searchCriteria.toDate`, `$top` (100 by default), and `$skip`; each push has `pushId`, `date`, `pushedBy`, `repository`, and `url`. Pushes are computed on request from the seed (`Simulation/PushCatalog.cs`): `pushesPerHour` per collection (default 6) across its repositories, from 120 days before the scenario started, each by one of the mock's users. An unknown repository is a placeholder 404 (`PlaceholderRepositoryNotFound`).

Sources: Learn's Get Pull Requests By Project, Get Pull Requests (by repository), and Repositories - List (api-version 7.0) for parameters and the GitPullRequest, GitRepository, IdentityRef, and IdentityRefWithVote definitions; api-version 7.0 has no time filter (`searchCriteria.minTime`, `maxTime`, and `queryTimeRangeType` arrive in 7.1). Fixtures: `GitPullRequest`, `GitRepository`, `IdentityRef`, `IdentityRefWithVote`, and the enums in `git-enums.json`.

F-043 implements these. Pull requests are computed on request from the seed and the simulated time (`Simulation/PullRequestCatalog.cs`), never stored: each collection opens `pullRequestsPerHour` (per collection, default 3, 0 to 100) from 120 days before the scenario started, ids rising with time; each lives 2 hours to 20 days and is then completed (about 85%) or abandoned (10%), or stays open for 20 to 100 days and is then abandoned, as a cleanup would; about 10% are drafts and 8% have merge conflicts while open; one to three reviewers vote over its life (10, 5, 0, -5, or -10). Each project has two to four repositories, the first named after the project, default branch `refs/heads/main`. Other `searchCriteria` parameters are accepted and ignored.

### Test

- `GET {collection}/{project}/_apis/test/runs` (F-042): with `minLastUpdatedDate` and `maxLastUpdatedDate` it is Runs - Query (both mandatory, at most 7 days apart, `$top` at most 100, `isAutomated`, `continuationToken`); with neither it is Runs - List (`$top`, `$skip`)

Sources: Learn's Runs - Query and Runs - List (api-version 7.0) for parameters and the TestRun, ShallowReference, and PipelineReference definitions. Fixtures: `TestRun`, `ShallowReference`, `PipelineReference`.

F-042 implements these. Test runs are computed on request from the completed builds (`Simulation/TestRunCatalog.cs`), never stored: pipelines of the CI, PR validation, Integration tests, and Nightly kinds run tests, each with a fixed catalogue of 30 to 90 tests seeded by the definition id, three of them flaky. A completed build that reached its Test task (not canceled or abandoned, not failed earlier) publishes one run, id equal to the build id: flaky tests fail about 30% of the time, and a build that failed in its Test task also has one to three real failures. Runs - Query orders by last update then id; its continuation token is opaque and names the last run returned. Unknown parameters such as `buildIds`, `buildDefIds`, `branchName`, `planIds`, and `state` are accepted and ignored.

### Analytics (OData)

- `GET {collection}/{project}/_odata/{version}/WorkItems` (F-044): the project-scoped WorkItems entity set (current state of each work item), with `$apply=groupby((WorkItemType, State), aggregate($count as Count))` or `$apply=aggregate($count as Count)` only

OData URLs carry their version in the path, so these routes take no `api-version`. Sources (Microsoft Learn, Azure DevOps Server 2022 view): OData API versioning (supported `v1.0`, `v2.0`, `v3.0-preview`, `v4.0-preview`; HTTP 410 with "The {version} OData endpoint for Analytics is not supported. ..." otherwise), OData query guidelines (the project-scoped URL is recommended; a refused query is 400 with `{"error":{"code":"0","message":...}}`; responses over 10,000 rows are paged with `@odata.nextLink`), and Aggregate work tracking data using Analytics (the groupby and aggregate forms). Fixtures: `AnalyticsWorkItemTypeStateCount` and `AnalyticsWorkItemCount`.

- `GET {collection}/{project}/_odata/{version}/TestResultsDaily` (F-042): only `$apply=filter(Workflow eq 'Build' and DateSK ge {yyyyMMdd})/groupby((Pipeline/PipelineName, Test/TestName, Test/ContainerName), aggregate(ResultCount with sum as ResultCount, ResultPassCount with sum as ResultPassCount, ResultFailCount with sum as ResultFailCount, ResultFlakyCount with sum as ResultFlakyCount))/filter(ResultPassCount gt 0 and ResultFailCount gt 0)`, on `v3.0-preview` and `v4.0-preview` only (Learn: "Analytics for Azure DevOps testing is supported with v3.0-preview and v4.0-preview versions"); released versions get a 400 OData error. Rows are the project's test results of build pipelines from that day on (by finish date), grouped by pipeline and test, with `Pipeline` and `Test` as nested objects. Fixtures: `AnalyticsTestResultsDailyFlaky`, `AnalyticsPipelineName`, `AnalyticsTestName`.

F-044 implements these. The counts come from the same work items WIQL returns for the project. Any other `$apply`, or any other system query option (`$filter`, `$select`, ...), is a 400 OData error saying what the mock serves; custom query options (not starting with `$`) are ignored, as OData does. A collection's `analytics` setting (default `true`) turns the routes off with a 404, so a client's fallback can be tested. The response is `application/json; odata.metadata=minimal` with `@odata.context` and `value`; the mock never pages (one row per type and state).

## Simulation engine

### Principles

- Uses `TimeProvider` everywhere. Tests use a fake time provider and advance time explicitly. No `DateTime.UtcNow` or `Task.Delay` in engine logic.
- Seeded random source. Same scenario plus same seed gives identical results.
- State changes happen in ticks. API reads take a consistent snapshot; they never see half-updated state.

How F-011 implements this (`src/AdoPulse.MockAdo/Simulation/`):

- The world moves in fixed steps of `stepSeconds` (default 5). Simulated now is the start time plus elapsed real time plus anything added with `/_mock/advance`, and every whole step that is due gets applied. The state therefore depends only on scenario, seed, start time, and elapsed simulated time: advancing one hour at once equals advancing 30 minutes twice.
- Randomness comes from `SimulationRandom`, a SplitMix64 generator written out in the code, so a seed gives the same sequence on every .NET version.
- Each step is a chain of `ISimulationStep` implementations, pure functions of the state and the random source (F-012 adds agents and jobs; F-013 builds: `BuildStep` runs after `AgentJobStep`, keeps every finished job as a completed build, and draws nothing from the random source; F-014 work items, which use their own seeded streams instead of the shared source).
- `SimulationEngine.Current` is an immutable `SimulationState`, replaced atomically after each step. Writers are serialized by a lock.
- `SimulationTicker` applies due steps every second on a `TimeProvider` timer. Tests inject their own `TimeProvider`, so time moves only when a test moves it.

### Lifecycle

```
Build queued      → job request created (queueTime), status notStarted
Agent available   → assignTime set, agent.assignedRequest set, status inProgress
Timeline          → stages, then jobs, then tasks move pending → inProgress → completed
Outcome           → per scenario rates: succeeded, partiallySucceeded, failed, canceled
Completed         → finishTime, result, agent.lastCompletedRequest, agent freed
```

Agents can go offline mid-job, get disabled, come back, and run different versions. In F-012 (`AgentJobStep`), each step: agents go offline (for 5 to 60 minutes) at `agentOfflineChancePerHour` and are disabled (for 30 to 240 minutes) at `agentDisableChancePerHour`; an agent going offline mid-job ends that job as `abandoned`; a disabled agent finishes its current job but takes no new one. Jobs arrive at `buildsPerHour` (Poisson) across the collection's build definitions, each tied to a pool (every pool gets at least one, the rest weighted by agent count), run for a time within `jobMinutes`, and finish with a result drawn from `outcomes` (`partiallySucceeded` maps to TaskResult `succeededWithIssues`). Queued jobs go first-in first-out to idle, enabled, online agents of their pool.

### Scenarios

JSON files in `src/AdoPulse.MockAdo/Scenarios/`, embedded in the mock and loaded by name only (never by path). They are validated on load: unknown properties, missing fields, negative counts, rates outside 0 to 1, outcome rates that do not sum to 1, duplicate names, and bad latency ranges are all reported together, each with its field path (for example `collections[0].pools[1].agents`). Beyond the example below, these are optional: `stepSeconds` (1 to 3600, default 5), per collection `historicalBuilds` (default 0), `analytics` (default `true`, F-044), `pullRequestsPerHour` (default 3, F-043), `jobMinutes` ([minimum, maximum] from 1 to 1440, default [3, 15]) and `agentDisableChancePerHour` (default 0), per pool `osDescription` (default `Linux`), and `chaos.dropRate` (default 0). Per collection, `workItems.count` is 0 to 500,000, and `workItems.createdPerHour` (default 6) and `workItems.changesPerHour` (default 30) are 0 to 10,000 (F-014).

A collection may list `pendingProjects` (F-051): projects stuck in `new`, `createPending`, or `deleting`, each with a `name` (not one of its wellFormed projects), a `state`, and `hoursAgo` (0 to 8760), the time since its last update. The default and large scenarios each have one, "Migration Sandbox", queued for creation 3 hours ago. Other routes know only the wellFormed projects.

```json
{
  "name": "default",
  "seed": 42,
  "collections": [
    {
      "name": "DefaultCollection",
      "projects": ["Platform", "Payments", "Portal"],
      "pools": [
        { "name": "Windows", "agents": 12, "versions": ["3.248.0", "3.246.0"] },
        { "name": "Linux", "agents": 6, "versions": ["3.248.0"] }
      ],
      "definitionsPerProject": 8,
      "buildsPerHour": 40,
      "outcomes": { "succeeded": 0.8, "partiallySucceeded": 0.05, "failed": 0.12, "canceled": 0.03 },
      "agentOfflineChancePerHour": 0.02,
      "workItems": { "count": 3000, "attachmentRate": 0.1 }
    }
  ],
  "chaos": { "latencyMs": [0, 50], "errorRate": 0, "rateLimitRate": 0 }
}
```

Provide at least `default`, `large` (200 agents, 50,000 historical builds), and `chaos` (latency, 429, 503, drops).

### Control endpoints (mock only)

Under `/_mock/`, protected by a mock admin key header, never present in the real app:

- `POST /_mock/reset` reload the current scenario
- `POST /_mock/advance?seconds=N` move simulated time forward
- `POST /_mock/scenario` switch scenario
- `GET  /_mock/state` summary for debugging

All four need the `X-Mock-Admin-Key` header and return the state summary. `seconds` must be a whole number from 1 to 604800 (one week). `/_mock/scenario` takes `{ "name": "chaos" }` and accepts only the shipped scenario names.

### Failure injection

Per route pattern: added latency range, chance of 429 with `Retry-After`, chance of 503, chance of dropped connection. Off in `default`, on in `chaos`.

### Service hooks

The emitter posts events to configured URLs: `build.complete`, the pipeline stage state changed event, `workitem.created`, `workitem.updated`. Payloads follow the service hooks event reference. Delivery runs in the background with retry and backoff and never blocks the simulation.

## Contract tests and the validation sprint

- Each endpoint has a contract test that checks the mock response against a fixture derived from the spec: property names, types, enum values, nullability.
- The same tests can run against a folder of recorded real responses. Inside the target network, record a handful of real responses, sanitize them with the provided script (names, emails, hostnames, tokens), and run the suite. Differences show exactly what to fix in the mock and the client.
- Fixtures never contain real data or secrets. Use obviously fake values like `agent-win-01` and `<redacted>`.

## Adding a new endpoint

Use `/mock-endpoint`. In short:

1. Add it to the endpoint table in docs/ARCHITECTURE.md and to this file.
2. Find the definition in the spec and note the source.
3. Write the fixture and contract test first.
4. Implement the route and wire it to the engine state.
5. Add paging, auth, and error cases.
6. Run `./verify.sh`.

## Open questions

Record anything the spec and docs don't settle. Each item gets resolved during the validation sprint.

Error bodies (F-010). Every case below returns the documented field set, `$id` `"1"`, `errorCode` `0`, and `eventId` `3000`, but the message and typeKey are placeholders; typeKeys start with `Placeholder` so they can't be mistaken for real ones. All live in `src/AdoPulse.MockAdo/Protocol/AdoErrors.cs`.

- Missing api-version: real status code, message, and typeKey (placeholder: 400, `PlaceholderApiVersionMissing`). Does ADO Server 2022 really reject a GET without api-version, or default it?
- Unsupported api-version (for example `6.0`, `7.1`, `7.0-preview.1` on a non-preview route): status, message, and typeKey (placeholder: 400, `PlaceholderApiVersionUnsupported`).
- Unknown collection: does the server answer with a JSON error, an HTML page, or a redirect, and with which status (placeholder: 404 JSON, `PlaceholderCollectionNotFound`)?
- Unknown `_apis` route: status and body (placeholder: 404 JSON, `PlaceholderApiRouteNotFound`).
- Invalid `$top` (`0`, negative, not a number) and malformed `continuationToken`: status and body (placeholder: 400, `PlaceholderInvalidPagingParameter`). Is `$top=0` really an error?
- Unexpected server error: body shape for a 500 (placeholder: 500, `PlaceholderUnexpectedError`, generic message).
- 401 responses: real body (the mock sends none) and the full `WWW-Authenticate` list. ADO Server typically offers Negotiate, NTLM, and Basic; the mock offers only `Basic realm="AdoPulse.MockAdo"`.
- Check order: the mock checks authentication, then the collection, then the route, then the api-version. Confirm which error wins when several apply, for example an unknown route without api-version.
- Agent pools: Learn describes TaskAgentPool as "a collection-level grouping of agents", which matches the mock's per-collection pools. Confirm on a real server that pool ids are unique across collections, as the mock assumes.

Endpoints and values (F-012):

- `pools/{poolId}/jobrequests` is not documented on Learn for 7.0 (only `agentclouds/{id}/requests` is). Confirm the route, its query parameters, the order of items, and how long finished requests stay listed.
- Unknown project in a project route: placeholder 404, `PlaceholderProjectNotFound`. Unknown or non-numeric pool id: placeholder 404, `PlaceholderPoolNotFound`. Invalid `poolType`, `stateFilter`, or `$skip`: placeholder 400, `PlaceholderInvalidParameter`.
- Null handling: the mock omits properties without a value (assignTime of a queued request, result before finishing, description of a project). Confirm whether the real server omits them or writes null.
- Values the mock chooses: agent `provisioningState` `Provisioned`; `maxParallelism` 1; job request `planType` `Build` and `jobName` `Build`; `receiveTime` equal to `assignTime`; owner name `yyyyMMdd.{buildId}`; project `url` `{base}/{collection}/_apis/projects/{id}`, visibility `private`, lastUpdateTime equal to creation time; pool `autoProvision` false, `autoUpdate` true, `options` `none`; osDescription strings in the scenarios; `systemCapabilities` limited to `Agent.Name`, `Agent.Version`, and `Agent.OS` (`Windows_NT`, `Linux`, `Darwin`); filters on names match case-insensitively.
- The result of a job whose agent goes offline: the mock uses `abandoned`. Confirm what the real server records and after what timeout.
- Documented fields the mock never sends (no simulated value yet): `TeamProjectReference.abbreviation`, `TeamProjectReference.defaultTeamImageUrl`, `TeamProjectReference.description` (sent only when a project has one; simulated projects have none); `TaskAgentPool.agentCloudId`, `TaskAgentPool.autoSize`, `TaskAgentPool.createdBy`, `TaskAgentPool.owner`, `TaskAgentPool.properties`, `TaskAgentPool.targetSize`; `TaskAgent._links`, `TaskAgent.accessPoint`, `TaskAgent.assignedAgentCloudRequest`, `TaskAgent.authorization`, `TaskAgent.pendingUpdate`, `TaskAgent.properties`, `TaskAgent.userCapabilities`; `TaskAgentJobRequest.agentSpecification`, `TaskAgentJobRequest.data`, `TaskAgentJobRequest.demands`, `TaskAgentJobRequest.hostId`, `TaskAgentJobRequest.lockedUntil`, `TaskAgentJobRequest.matchedAgents`, `TaskAgentJobRequest.matchesAllAgentsInPool`, `TaskAgentJobRequest.orchestrationId`, `TaskAgentJobRequest.planGroup`, `TaskAgentJobRequest.priority`, `TaskAgentJobRequest.queueId`, `TaskAgentJobRequest.serviceOwner`, `TaskAgentJobRequest.statusMessage`, `TaskAgentJobRequest.userDelayed`; `TaskAgentReference._links`, `TaskAgentReference.accessPoint`; `TaskOrchestrationOwner._links`. A contract test fails if a field is neither sent nor listed here.
- Collection names: AdoPulse accepts letters, digits, spaces, `-`, `_`, and `.` (1-64, not starting or ending with `.`) for profile collections (F-020). Confirm Azure DevOps Server's real naming rules and widen the rule if real names fall outside it.
- Continuation tokens: the mock's token is an opaque base64url string. Real tokens differ per endpoint (some are dates or IDs); the client must treat them as opaque either way.
- Listing project collections (F-029): find the Azure DevOps Server operation that lists the instance's collections, with its URL, api-version, response fields, and required permission. It was not found in Learn's REST 7.0 reference (the project-collections pages tried return 404; the Core index lists only projects and teams). Until it is confirmed, the mock does not serve it and profiles list their collections explicitly.
- Windows sign-in to ADO Server (F-021): the mock accepts only Basic (a PAT). On the first run inside the real network, confirm that a `WindowsCredentials` connection (`DOMAIN\user` and password) and an `Integrated` one sign in through Negotiate (Kerberos, or NTLM when Kerberos is not available), which `WWW-Authenticate` schemes the server offers, and that NTLM works from a Linux host with `gss-ntlmssp` installed.

Builds, definitions, and timelines (F-013). Learn shows no sample responses for these pages, so each item below is the mock's simplest choice consistent with the reference:

- Unknown or non-numeric build id, or a build of another project: placeholder 404, `PlaceholderBuildNotFound`. A timeline id other than the build's: placeholder 404, `PlaceholderTimelineNotFound`. Invalid `statusFilter`, `resultFilter`, `minTime`, `maxTime`, `definitions`, `buildIds`, `queryOrder`, or `definitionIds`: placeholder 400, `PlaceholderInvalidParameter`; invalid `$top` or `continuationToken`: `PlaceholderInvalidPagingParameter`.
- Builds - List: the default order (the mock uses `queueTimeDescending`), the default and maximum page size (the mock uses 1,000), whether `minTime` and `maxTime` are inclusive (the mock uses minTime inclusive, maxTime exclusive), what time they filter on when `queryOrder` is not given (the mock uses queue time), where builds without a start or finish time sort under a start or finish time order (the mock puts them last, by id), and the continuation token format (the mock's is opaque base64url naming the last build returned). Does `statusFilter` accept a comma-separated list on a real server? The mock takes one value. The mock ignores `branchName`, `buildNumber`, `deletedFilter`, `maxBuildsPerDefinition`, `properties`, `queues`, `reasonFilter`, `repositoryId`, `repositoryType`, `requestedFor`, and `tagFilters`.
- Definitions - List: does `name` support wildcards other than `*`, and what is the default order? The mock ignores the parameters listed in the Build section above.
- An `abandoned` job (agent went offline mid-job) has no BuildResult value; the mock records the build as `failed`. Confirm what the real server records.
- Timeline shape: one Stage, one Phase, and one Job per build (the simulation has one job request per build), with record names `Build` for all three and fixed task names. Real single-stage YAML pipelines may use names like `__default`. Confirm the names, and whether records of a queued (`notStarted`) build exist as `pending` (the mock returns them) or the timeline is empty.
- Tasks after a failed or canceled task: the mock marks them `completed` with result `skipped` and no start or finish time, and skips the Finalize Job task too. Confirm the real state and result, whether skipped records carry times, and whether always-run tasks still run. The issue messages (`{task} failed.`, `{task} reported a warning.`) and the counts on Stage, Phase, and Job (always 0) are placeholders.
- `timelineId` other than the plan id, `changeId`, and `planId`: the mock serves one timeline per build with id equal to the plan id and ignores `changeId` and `planId`. Confirm whether the build timeline id really equals `orchestrationPlan.planId`, and how `changeId` filters records.
- Values the mock chooses: build `url` `{base}/{collection}/{projectId}/_apis/build/builds/{id}`, `uri` `vstfs:///Build/Build/{id}`; definition `url` `{base}/{collection}/{projectId}/_apis/build/definitions/{id}`, `uri` `vstfs:///Build/Definition/{id}`, `path` `\`, `type` `build`, `queueStatus` `enabled`, `revision` 1, `quality` `definition`; timeline `url` `.../build/builds/{id}/timeline/{timelineId}`; `queue` is the definition's pool with the pool's id and name (the simulation has no separate queues; real queue ids differ from pool ids); `priority` `normal`; `reason` `individualCI`, `manual`, or `schedule`; `sourceBranch` `refs/heads/main`; `sourceVersion` a random 40-character hex string; `lastChangedDate` the latest of queue, start, and finish time; `retainedByRelease` false; `tags` empty; `plans` holds only the orchestration plan; record `attempt` 1 and `lastModified` the record's latest time (the queue time while pending).
- Documented fields the mock never sends: `Build._links`, `Build.agentSpecification`, `Build.buildNumberRevision`, `Build.controller`, `Build.deleted`, `Build.deletedBy`, `Build.deletedDate`, `Build.deletedReason`, `Build.demands`, `Build.lastChangedBy`, `Build.logs`, `Build.parameters`, `Build.properties`, `Build.quality`, `Build.queueOptions`, `Build.queuePosition`, `Build.repository`, `Build.requestedBy`, `Build.templateParameters`, `Build.triggerInfo`, `Build.triggeredByBuild`, `Build.validationResults`; `DefinitionReference.createdDate`; `BuildDefinitionReference._links`, `BuildDefinitionReference.authoredBy`, `BuildDefinitionReference.createdDate`, `BuildDefinitionReference.draftOf`, `BuildDefinitionReference.drafts`, `BuildDefinitionReference.latestBuild`, `BuildDefinitionReference.latestCompletedBuild`, `BuildDefinitionReference.metrics`; `AgentPoolQueue._links`, `AgentPoolQueue.url`; `TaskOrchestrationPlanReference.orchestrationType`; `Timeline.changeId`, `Timeline.lastChangedBy`; `TimelineRecord._links`, `TimelineRecord.changeId`, `TimelineRecord.currentOperation`, `TimelineRecord.details`, `TimelineRecord.identifier`, `TimelineRecord.log`, `TimelineRecord.percentComplete`, `TimelineRecord.previousAttempts`, `TimelineRecord.queueId`, `TimelineRecord.resultCode`, `TimelineRecord.task`, `TimelineRecord.url`; `Issue.category`, `Issue.data`. A contract test fails if a field is neither sent nor listed here.

Work items and WIQL (F-014):

- Decisions recorded 2026-11-17 (user): keep Task's `Active` state (Microsoft documents it in the Agile process workflow diagram, not in a table; confirm on a real server); keep the WIQL subset as widened in F-014 (`System.Id` conditions, `System.Title` and further SELECT and ORDER BY fields, an optional WHERE, collection-scope WIQL, and `asOf`, `errorPolicy`, and more `$expand` values on Work Items - List), since each comes from the 7.0 reference; keep the error over 20,000 results, and clients also treat exactly 20,000 results as possibly truncated; keep accepting `fields` with `$expand` (AdoPulse never sends both); serve Work Items - List and Updates - List at collection scope only for now.
- Over 20,000 WIQL results: Learn's work tracking limits page gives "Query results: 20,000 items" for Azure DevOps Server 2022 without saying what happens, and for Azure DevOps Services says "Results are truncated at 20,000 items - no error is shown". The mock follows this file's spec and fails the request (placeholder 400, `PlaceholderWiqlTooManyResults`). Confirm the server's real behavior, status, and body, and whether `$top` avoids it (the mock lets `$top` of 20,000 or fewer through). Until then a client should split a query that returns exactly 20,000 items as well as one that fails.
- WIQL outside the mock's subset: placeholder 400, `PlaceholderWiqlNotSupported`. Real WIQL syntax errors have their own messages (TF codes); confirm the status and body of a syntax error, of an unknown field, and of `@project` posted without a project.
- Work item types and states (F-040):
  - Learn documents both responses as bare arrays (`WorkItemType[]`, `WorkItemStateColor[]`), but both samples show a `{"count", "value"}` envelope; the mock sends the envelope, as for every other list. Confirm against a real server.
  - `category` is a plain string with no documented values. The mock uses `Proposed`, `InProgress`, `Resolved`, and `Completed` (from the States - List sample) and `Removed`, the category Learn's workflow-and-state-categories page names for Removed states (its API spelling is not shown anywhere on Learn: confirm). AdoPulse must not assume this list: it shows any category the server sends.
  - Processes: every project is Agile unless `workItems.processes` in the scenario names another process for it; `scrumCustom` is Scrum (only the states Learn's category table lists) plus a custom "Change Request" type with a custom "Ready for QA" state in InProgress. The custom type and state are a deliberate custom example, not a Microsoft default. Which Scrum types have a Removed state is not on that page; the mock gives it to Product Backlog Item, Feature, and Epic.
  - Values the mock chooses: type `description` "{type} work items.", `color` per type, `icon.id` `icon_{reference name tail}` with a matching `url`, state colors by category (`b2b2b2`, `007acc`, `ff9d00`, `339933`, and `ffffff` for Removed; `5688E0` for the custom state), the custom type's reference name `Custom.ChangeRequest`, and `isDisabled` always false.
  - Documented fields the mock never sends: `WorkItemType._links`, `WorkItemType.fields`, `WorkItemType.fieldInstances`, `WorkItemType.transitions`, `WorkItemType.xmlForm`.
  - An unknown type in States - List: placeholder 404, `PlaceholderWorkItemTypeNotFound`.
- Too many ids in Work Items - List: placeholder 400, `PlaceholderTooManyWorkItemIds`. Unknown work item id (with `errorPolicy=fail`, and in Updates - List): placeholder 404, `PlaceholderWorkItemNotFound`. With `errorPolicy=omit` the mock leaves unknown items out; confirm whether the real server leaves them out or returns `null` in their place. A missing or bad `ids`, `fields`, `$expand`, `errorPolicy`, or `asOf`, a bad WIQL body, `$top`, or `timePrecision`: placeholder 400, `PlaceholderInvalidParameter`.
- Pending projects (F-051): (1) Learn documents the `ProjectState` values `new`, `createPending`, and `deleting` and the `stateFilter` parameter, but not how long a real server keeps a project in each state, whether `lastUpdateTime` is set for a project still being created, or whether `stateFilter=all` includes them in practice; the mock returns them for their own state and `all`, with `lastUpdateTime` set `hoursAgo` before the simulated time. AdoPulse counts a project as stuck only when `lastUpdateTime` is more than 30 minutes old, and leaves out one without it. (2) Each pending project's id is derived from its collection and name, so it is stable across restarts.
- People (F-050): the mock has 12 users, user N being "Mock User NN" (account `MOCK\userNN`) with an id derived from N, the same identity in work item updates (`revisedBy`), `System.ChangedBy`, builds (`requestedFor`), pull requests, and pushes, as on a real server. `System.ChangedBy` is sent when asked for with `fields` or `$expand=all` (Learn's default sample includes it; the mock's default fields do not), as an identity with `displayName`, `url`, `id`, and `uniqueName`; Learn's sample also shows `_links`, `imageUrl`, and `descriptor`, which the mock leaves out. A build's `requestedFor` is chosen from the build id; the mock sends no `requestedBy`. Real servers also list service identities (for example a build service account) as people; Learn documents no way to tell them apart, so AdoPulse counts them as people.
- Pushes (F-050): Pushes - List states no default `$top` and no order; the mock sends 100 by default, newest first, as the Learn sample's falling push ids suggest. Fields left out: `GitPush._links`, `GitPush.commits`, and `GitPush.refUpdates` (also with `searchCriteria.includeRefUpdates`, which the mock ignores); `searchCriteria.pusherId`, `searchCriteria.refName`, and `searchCriteria.includeLinks` are ignored. Push ids rise with time across the collection rather than per repository. An unknown repository answers a placeholder 404, `PlaceholderRepositoryNotFound`.
- Pull request order (F-050): Get Pull Requests By Project does not state its order, so AdoPulse never pages pull requests until an old one appears; the usage collector reads the open ones in full each run.
- Identities (F-052): (1) Learn's Read Identities samples show a cloud user (`Microsoft.IdentityModel.Claims.ClaimsIdentity;...`) and an Azure DevOps group (`Microsoft.TeamFoundation.Identity;...`, subject descriptor `vssgp....`), but no AD (Windows) user or group; the mock gives AD identities the placeholder descriptor type `System.Security.Principal.WindowsIdentity` with a SID-like identifier and a `win....` subject descriptor. AdoPulse therefore tells an AD group only by elimination: a container whose descriptor is not an Azure DevOps group. (2) The definition types `descriptor`, `members`, and `memberOf` as IdentityDescriptor objects, but the samples send strings; the mock sends strings and AdoPulse reads either. (3) How to list a project's custom groups is not documented: AdoPulse finds the standard groups by name with `LocalGroupName` and takes custom ones from the direct members of `[Project]\Project Valid Users`, which the mock returns. (4) How complete an AD group's expanded membership is depends on the server's synced copy of the directory, which Learn does not describe. (5) Values the mock chooses: `filterValue` matches whole names for `AccountName`, `MailAddress`, and `LocalGroupName`, any part of the display name for `DisplayName`, and any part of the display name or account for `General`; Learn documents neither partial matching nor a wildcard, so AdoPulse removes `*` from a search and sends the rest, and how a real server matches part of a name is an open question; unknown descriptors or ids are left out; no search parameter, an unknown `searchFilter` or `queryMembership`, or a filter without a value is a placeholder 400 (`PlaceholderInvalidParameter`); an unknown team is a placeholder 404 (`PlaceholderTeamNotFound`); mail addresses are `userNN@mock.example`. (6) Fields left out: `Identity.customDisplayName`, `Identity.masterId`, `Identity.socialDescriptor`, `Identity.uniqueUserId`, `Identity.isContainer` for a person (as in the user sample), and `WebApiTeam.identity` (only with `$expandIdentity`, which the mock ignores, as it does `$mine`, `$top`, and `$skip` on teams).
- Attachment content (F-045): (1) Learn documents Attachments - Get as `200 OK` with type `string` and media types `application/octet-stream` and `application/zip`, and states no status for an unknown id; the mock answers a placeholder 404 (`PlaceholderAttachmentNotFound`). (2) Range requests are not documented, so AdoPulse reads the response as a stream and stops after 512 bytes rather than asking for a range; confirm the server lets a client close a download early without side effects. (3) Content length, `Content-Disposition`, and whether the server ever redirects the download are not documented; the mock sends the bytes directly. (4) The mock serves at most 64 KB and makes the content up; a real file's first bytes are what matter here.
- Attachments (F-041): (1) The work item web link `{base}/{collection}/{project}/_workitems/edit/{id}` that AdoPulse builds is not in the reference; confirm it on the server. (2) AdoPulse keys an attachment by the GUID in its relation `url` (`.../_apis/wit/attachments/{guid}`); confirm the URL shape and that the GUID is unique per collection. (3) AdoPulse reads relations with `$expand=relations` and no `fields`, since whether the server accepts both together is unconfirmed (see below); confirm that the default fields then include `System.Title` and `System.WorkItemType`, as the mock and the Learn sample do.
- Pull requests (F-043): (1) The order of Get Pull Requests By Project is not documented; the mock returns newest first (id descending), and AdoPulse's reading of closed pull requests relies on newer ones coming first. (2) The default and largest `$top` are not documented; the mock defaults to 101 and has no limit. (3) Learn's table says the response is a bare `GitPullRequest[]` while its sample wraps it in `{"value": [...], "count": n}`; the mock wraps it. (4) The pull request web link `{base}/{collection}/{project}/_git/{repository}/pullrequest/{id}` that AdoPulse builds is not in the reference; confirm it on the server. (5) Values the mock chooses: titles from a fixed list, `sourceRefName` `refs/heads/feature/{id}`, `codeReviewId` equal to the id, repository `size`, `url`, `remoteUrl` and `webUrl`, identities `Mock User NN` / `MOCK\userNN`, a merge status of `conflicts` or `succeeded`, and no closed date on active pull requests (omitted, like every property without a value). (6) Errors: an unknown status or a bad `$top` or `$skip` is a placeholder 400 (`PlaceholderInvalidParameter`); Get Pull Request By Id states no status for a missing pull request, so an unknown id, or one of another project, is a placeholder 404 (`PlaceholderPullRequestNotFound`). (7) Documented fields the mock never sends: `GitPullRequest._links`, `GitPullRequest.artifactId`, `GitPullRequest.autoCompleteSetBy`, `GitPullRequest.closedBy`, `GitPullRequest.commits`, `GitPullRequest.completionOptions`, `GitPullRequest.completionQueueTime`, `GitPullRequest.description`, `GitPullRequest.forkSource`, `GitPullRequest.hasMultipleMergeBases`, `GitPullRequest.labels`, `GitPullRequest.lastMergeCommit`, `GitPullRequest.lastMergeSourceCommit`, `GitPullRequest.lastMergeTargetCommit`, `GitPullRequest.mergeFailureMessage`, `GitPullRequest.mergeFailureType`, `GitPullRequest.mergeId`, `GitPullRequest.mergeOptions`, `GitPullRequest.remoteUrl`, `GitPullRequest.workItemRefs`, `GitRepository._links`, `GitRepository.parentRepository`, `GitRepository.sshUrl`, `GitRepository.validRemoteUrls`, `IdentityRef._links`, `IdentityRef.descriptor`, `IdentityRef.directoryAlias`, `IdentityRef.imageUrl`, `IdentityRef.inactive`, `IdentityRef.isAadIdentity`, `IdentityRef.isContainer`, `IdentityRef.isDeletedInOrigin`, `IdentityRef.profileUrl`, `IdentityRefWithVote._links`, `IdentityRefWithVote.descriptor`, `IdentityRefWithVote.directoryAlias`, `IdentityRefWithVote.imageUrl`, `IdentityRefWithVote.inactive`, `IdentityRefWithVote.isAadIdentity`, `IdentityRefWithVote.isContainer`, `IdentityRefWithVote.isDeletedInOrigin`, `IdentityRefWithVote.profileUrl`, `IdentityRefWithVote.votedFor`.
- Test runs (F-042): (1) Runs - Query's response: Learn's table says a bare `TestRun[]`, while Runs - List's sample wraps runs in `{"value": [...], "count": n}`; the mock wraps both. (2) How Runs - Query returns its next continuation token is not documented; the mock uses the `x-ms-continuationtoken` header like the other APIs. (3) The run's `name`, `url` (`{base}/{collection}/{projectId}/_apis/test/Runs/{id}`), `webAccessUrl` (`.../_TestManagement/Runs?runId={id}`), `createdDate` (the build's start), `revision` 1, and the run id equal to the build id are the mock's choices. (4) Whether `pipelineReference.pipelineId` is the build definition id (Learn: "Reference of the pipeline with which this pipeline instance is related."); the mock sends the definition id, and AdoPulse names pipelines from the stored build instead. (5) Errors: a missing date, a window over 7 days, or `$top` over 100 is a placeholder 400 (`PlaceholderInvalidParameter`). (6) Documented fields the mock never sends: `TestRun.buildConfiguration`, `TestRun.comment`, `TestRun.controller`, `TestRun.customFields`, `TestRun.dropLocation`, `TestRun.dtlAutEnvironment`, `TestRun.dtlEnvironment`, `TestRun.dtlEnvironmentCreationDetails`, `TestRun.dueDate`, `TestRun.errorMessage`, `TestRun.filter`, `TestRun.iteration`, `TestRun.lastUpdatedBy`, `TestRun.owner`, `TestRun.phase`, `TestRun.plan`, `TestRun.postProcessState`, `TestRun.release`, `TestRun.releaseEnvironmentUri`, `TestRun.releaseUri`, `TestRun.runStatistics`, `TestRun.substate`, `TestRun.tags`, `TestRun.testEnvironment`, `TestRun.testMessageLogId`, `TestRun.testSettings`, `PipelineReference.jobReference`, `PipelineReference.phaseReference`, `PipelineReference.stageReference`.
- Test analytics (F-042): (1) Azure DevOps' own flaky detection is "only available on Azure DevOps Services" (Learn, flaky test management), so whether `ResultFlakyCount` is ever filled on Server 2022 is unknown; the mock always sends 0. (2) Whether Analytics' `Pipeline/PipelineName` matches the build definition name exactly (AdoPulse matches by name). (3) Grouping by navigation properties returns nested objects (`{"Pipeline": {"PipelineName": ...}}`) in the mock, as OData does; confirm the server's shape. (4) Which day `DateSK` uses (the mock: the build's finish date in UTC). (5) Learn's samples use `v4.0-preview` and say v3.0-preview or later; whether Server 2022 answers the released versions for test entities with a 400 like the mock is not documented.
- Analytics OData (F-044): (1) whether the WorkItems entity set leaves out deleted work items (Learn says so for WorkItemRevisions only; the mock's store has no deleted items); (2) what a collection without Analytics, or with it paused, answers (the mock: placeholder 404, `PlaceholderApiRouteNotFound`); (3) the exact response of `groupby((WorkItemType, State), ...)`: Learn shows rows only for `groupby((WorkItemType))`, and its examples differ on `@odata.context` (the guidelines show one, the aggregation page does not), so the mock sends `@odata.context` ending `$metadata#WorkItems`, which a real server may spell differently (for example with the grouped columns); (4) the status and body when the account lacks "View analytics" (Learn quotes the message, not the status); (5) whether an unknown project on an OData route answers like the REST routes (the mock: placeholder 404, `PlaceholderProjectNotFound`).
- `fields` together with `$expand`: the mock accepts both (fields wins); the real server may refuse the combination. Check before a client relies on it.
- Date semantics: Learn says `@today` is midnight "on the local computer that runs the query" and literals without a zone are local time; the mock's local time is UTC. Without `timePrecision`, the mock compares dates by day and refuses a literal with a time of day (Learn does not say what the server does with one); confirm. `timePrecision=true` compares to the tick. Only ISO 8601 literals are accepted, not locale formats.
- String comparisons ignore case, results without ORDER BY come in id order, and ORDER BY ties go by id: confirm against the server's collation and default order.
- Work item type states (Agile process): Learn names Bug, Epic, Feature, and User Story states in text (category table and workflow text) and Test Case's Design, Ready, Closed. Task's Closed and Removed appear only in the Query By Wiql sample, and Task's Active only in a workflow diagram. Confirm Task's states, and whether Epic and Feature have a Resolved state (Learn's table lists Resolved only for Bug, the workflow text also for User Story).
- Values the mock chooses: area and iteration path equal the project name; titles `{type} {id}`; `revisedBy` users `Mock User NN` / `MOCK\userNN` with `url` `{base}/{collection}/_apis/Identities/{id}` (real ones point at the identity service); work item `url` `{base}/{collection}/_apis/wit/workItems/{id}`, field `url` `{base}/{collection}/_apis/wit/fields/{referenceName}`, attachment `url` `{base}/{collection}/_apis/wit/attachments/{guid}` (the mock does not serve attachment content), update `url` `{base}/{collection}/{projectId}/_apis/wit/workItems/{id}/updates/{n}`; `_links` only `self` and `workItemUpdates`; `relations` left out when an item has none; `sortColumns` an empty array without ORDER BY; `queryResultType` sent although the Learn sample omits it.
- Fields of a work item the Learn samples show but the mock never sends: `System.Reason`, `System.CreatedBy`, `System.AuthorizedAs`, `System.AreaId`, `System.IterationId`, `System.NodeName`, `System.Watermark`, `System.PersonId`, `System.Description`, and process fields such as `Microsoft.VSTS.Common.Priority`. Updates leave out `System.Watermark`, `System.Reason`, and `Microsoft.VSTS.Common.StateChangeDate`.
- Documented properties the mock never sends: `WorkItemQueryResult.workItemRelations` (flat queries only); `WorkItem.commentVersionRef`; `WorkItemUpdate._links`; `WorkItemRelationUpdates.removed` and `WorkItemRelationUpdates.updated` (attachments are only added); `IdentityReference._links`, `IdentityReference.descriptor`, `IdentityReference.directoryAlias`, `IdentityReference.imageUrl`, `IdentityReference.inactive`, `IdentityReference.isAadIdentity`, `IdentityReference.isContainer`, `IdentityReference.isDeletedInOrigin`, `IdentityReference.name`, `IdentityReference.profileUrl`. A contract test fails if a field is neither sent nor listed here.
