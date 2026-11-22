# Architecture

## Goals

- One self-hosted app that monitors Azure DevOps Server 2022 and, later, Azure DevOps Services.
- Installable by anyone: configure a connection, done. No code changes per environment.
- Runs on IIS, in a container, or behind nginx/Apache, on Windows or Linux.
- Fast: the browser never waits on Azure DevOps.
- Works fully offline at runtime (air-gapped networks).

## The big picture

```
                    ┌──────────────────────────── AdoPulse ───────────────────────────┐
 Azure DevOps       │                                                                  │
 (real or mock)     │  Collector ──► Data (EF Core) ──► Dashboard API ──► React SPA    │
  REST / OData ◄────┤     ▲                                  │                        │
  Service hooks ───►│     │                                  └─► SignalR hub ──► SPA  │
                    │  Webhook receiver                                                │
                    └──────────────────────────────────────────────────────────────────┘
```

1. The **collector** polls Azure DevOps on a schedule and also accepts service hook events. It normalizes responses into snapshots and writes them to the database.
2. The **dashboard API** reads only from the database. It returns small, pre-shaped JSON for each widget.
3. After each collector cycle, the **SignalR hub** pushes deltas to connected browsers.
4. The **SPA** renders from cached data instantly (TanStack Query), then applies live updates.

The browser never calls Azure DevOps and never sees credentials.

## Projects and dependency rules

| Project | Responsibility | May reference |
|---|---|---|
| AdoPulse.Core | Domain models, interfaces (`IAgentSource`, `IClock` via TimeProvider, etc.), pure logic such as wait time percentiles | nothing |
| AdoPulse.AzureDevOps | Typed REST client, ADO DTOs (from the 7.0 spec), mapping to Core models, capability probe, auth handlers | Core |
| AdoPulse.Data | DbContext, entity configuration, migrations per provider (SQLite now; SQL Server after ADR 0005) | Core |
| AdoPulse.Collector | Scheduled jobs, webhook processing, retention | Core, AzureDevOps, Data |
| AdoPulse.Api | Host, endpoints, hubs, auth, security headers, static SPA hosting | all of the above |
| AdoPulse.MockAdo | Fake ADO server and simulation engine; standalone host | nothing in src (it must not share DTOs with the client, so the two can't hide each other's mistakes) |

These rules are enforced by `tests/AdoPulse.Architecture.Tests` (the table is mirrored in `DependencyRules.cs`; change both together). A new src project fails the build gate until it has a rule.

The rule about MockAdo is deliberate. If the mock and the client shared DTO classes, a wrong field name would be wrong in both places and every test would pass. They are written separately, each from the spec, and contract tests catch disagreements.

## Connection profiles

A profile describes one Azure DevOps target:

| Field | Example | Notes |
|---|---|---|
| Name | `Prod ADO` | Shown in the connection selector |
| Kind | `Server` or `Services` | Drives defaults |
| BaseUrl | `https://ado.example.local` | https required outside the mock |
| Collections | `["DefaultCollection"]` | Organization name for Services |
| ApiVersion | `7.0` | `7.1` for Services |
| Auth | `Pat`, `WindowsCredentials` (a `DOMAIN\user` or `user@domain` account and its password), `Integrated`; `EntraClientCredentials` with F-062 | Secrets stored encrypted, write-only |
| TrustedCaBundle | path to a PEM file | For internal CAs, optional |
| Capabilities | detected | Set by the probe, can be overridden by Admin |

Profiles live in the database and can be seeded from configuration for unattended installs.

F-020 details: `api-version` is `7.0` and auth is `Integrated` or `Pat` until F-062 adds Services, Entra ID, and `7.1`. Base URLs must be https, except http to a loopback host (the mock) in the Development environment; credentials, query strings, and fragments are rejected. Collection names use letters, digits, spaces, `-`, `_`, and `.` (1-64, not starting or ending with `.`), a conservative rule until Microsoft's exact rules are confirmed. `Connections:Seed:N:Name`, `Kind`, `BaseUrl`, `Collections:M`, `ApiVersion`, `AuthMode`, `Secret`, and `TrustedCaBundlePath` create a profile at startup only when its name is new; an invalid seed stops startup. Deleting a profile keeps its collected history until retention removes it.

### Capability detection

On save and then daily, the probe calls a few cheap endpoints and records what works: build, distributed task, work items, Analytics OData, test, git, and for on-prem the optional activity log SQL connection. Features that need a missing capability are hidden in the UI with a short explanation, never shown as broken.

F-021 probes `core` (projects) and `distributedTask` (pools) in every collection, and F-032 adds `build` (the builds of the collection's first project, `$top=1`; a collection without projects leaves it unchecked) F-040 `workItems` (the first project's work item types), F-042 `test` (the first project's test runs, `$top=1`), F-043 `git` (the first project's repositories), and F-044 `analytics` (the first project's Analytics OData `WorkItems?$apply=aggregate($count as Count)`, version `v2.0`, where a 400 or 410 also means not available); each later feature adds its area together with the matching mock route. Per area it records `available`, `notPermitted` (403), or `notAvailable` (404), and an area is available only if every collection has it. A refused sign-in, a missing collection, or an unreachable server fails the whole probe with a message saying which. The result (time, summary, areas, and the available areas as capabilities) is saved on the profile. It runs when an Admin presses Test connection and after each save (Settings triggers it); the daily run comes with F-023.

## Collector

- One scheduler, many jobs. Each job type has its own interval (agents and running builds 15 to 30 seconds, queue 30 seconds, definitions and projects 15 minutes).
- A job never overlaps with itself. If a run takes longer than the interval, the next one is skipped and logged.
- Each run writes a `CollectorRun` record: profile, collection, job, start, end, item count, error. The API exposes lag per job so the UI can show freshness.
- One failing profile, collection, or project never stops the others.
- Service hooks give near real time updates. Polling stays on as the reconciliation loop, because webhooks can be lost.

How F-023 implements this (`src/AdoPulse.Collector`):

| Setting | Meaning |
|---|---|
| `Collector:Mode` | `InProcess` (default: the API collects), `Standalone` (only `AdoPulse.Api collector` collects; set the API to `Disabled`), or `Disabled`. Anything else fails startup. |
| `Collector:Jobs:Agents:IntervalSeconds`, `:Enabled` | The agents job's interval (default 30, 10 to 3600) and whether it runs. Later jobs get their own entries. |
| `Collector:Jobs:Builds:IntervalSeconds`, `:Enabled`, `:MaxFailureDetailsPerRun` | The builds job (F-032): default 60, 10 to 3600. Per project it captures every build in progress with its stages (the timeline's Stage records in order) and records each completed build once (from 7 days back on the first run, then from 10 minutes before the newest stored finish time). Running builds are saved first; completed builds are saved page by page, at most 2,000 per project per run, so a large backfill spreads over several runs and a run stopped by its time limit keeps its progress. After the running capture, the run keeps to a time budget: it stops starting reads at 75% of `Collector:RunTimeoutSeconds`, keeps what it saved, and succeeds. For failed builds not read yet (F-033), newest first and at most `MaxFailureDetailsPerRun` per collection per run (default 200, at least 1), first for failures already stored (so a long backfill cannot starve them) and then for those the run stored, it reads the timeline once and stores the first failed or abandoned task, the Job and Stage above it (through `parentId`), and the task's first error message (else the job's), at most 500 characters; a timeline that is gone (404) or not permitted (403) marks the build's details unavailable, and other errors fail the run so the next one tries again. Only result `failed` counts as a failure. Who requested a build is not stored. Skipped when the last probe found `build` not permitted or not available. |
| `Collector:Jobs:Attachments:IntervalSeconds`, `:Enabled`, `:MaxWorkItemsPerRun`, `:InspectContent`, `:MaxInspectionsPerRun` | The attachments job (F-041): default every 900 seconds. Per project it finds work items with attachments changed since the last run (the first run looks back 30 days) by id-keyset WIQL (`[System.AttachedFileCount] > 0`, `[System.ChangedDate]` with `timePrecision=true`), reads them 200 at a time with `$expand=relations` (no `fields`), and stores each `AttachedFile` relation attached within the last 30 days once, keyed by the GUID in its url: work item id, project, type, title (at most 200 characters), file name (at most 200 characters), size, and attach date; never who attached it. A work item is a test case when its type's reference name is `Microsoft.VSTS.WorkItemTypes.TestCase` (Work Item Types - List), so no type names are assumed. `MaxWorkItemsPerRun` (default 2,000, at least 200) caps work items read per project per run; an unfinished read continues next run after the last id reached. A run stops starting reads at 75% of `Collector:RunTimeoutSeconds` and succeeds. Skipped when the last probe found `workItems` not permitted or not available. F-045: unless `InspectContent` is `false` (default `true`), attachments not yet inspected are then read newest first, at most `MaxInspectionsPerRun` (default 500, at least 10) per collection per run within the same time budget: the first 512 bytes only (Attachments - Get), from which `AdoPulse.Core.Files.FileSignature` tells the real type and whether the extension fits; only those two are stored (docs/SECURITY.md, Attachment content). A failed read stores `unknown`; after three in a row the rest wait for the next run. File names cut to 200 characters keep their extension. |
| `Collector:Jobs:PullRequests:IntervalSeconds`, `:Enabled`, `:MaxClosedPerRun` | The pull requests job (F-043): default every 300 seconds. Per project it reads every active pull request with Get Pull Requests By Project (api-version 7.0, which has no time filter and pages only by `$top` and `$skip`; pages of 100), and reads each stored as active that is no longer listed with Get Pull Request By Id (a 404 drops it). Abandoned and then completed pull requests (abandoned first, as they are fewer) are read newest first: new ones from the top until a page holds only known ones, then any unfinished backlog from where it stopped (shifted by the new ones, re-reading one page), back to 30 days before the first run; `MaxClosedPerRun` (default 1,000, at least 100) caps those newly stored per project per run (checked before each page, so the page that crosses it is still stored whole). Stored: id, project, repository, target branch, status, draft, creation and closed dates, merge status, title (at most 200 characters), and the review state as counts (approvals at vote 10 or 5, rejections at -10, waiting for author at -5, required reviewers at 0); never who wrote or reviewed it. A run stops starting reads at 75% of `Collector:RunTimeoutSeconds` and succeeds. Skipped when the last probe found `git` not permitted or not available. |
| `Collector:Jobs:Tests:IntervalSeconds`, `:Enabled` | The tests job (F-042): default every 300 seconds. Per project it reads automated test runs with Runs - Query (api-version 7.0) from where the last run stopped (the first run looks back 30 days), in windows of at most 7 days (the query's limit), pages of 100, with the continuation token; each completed run is stored once (id, project, pipeline definition id and name from the stored build where known, else `Pipeline {id}`, build id, total, passed, failed, not applicable, incomplete, completed date, duration; no titles, no people). A window that reaches now makes the next run start 10 minutes earlier. Where the last Test connection found `analytics` available, the flaky tests of the last 7 and 30 days are refreshed at most hourly, each from one Analytics `TestResultsDaily` query (OData `v4.0-preview`), and stored as a snapshot: a test is flaky when it both passed and failed on one pipeline in the window (Azure DevOps' own flaky detection is a Services feature). A run stops starting reads at 75% of `Collector:RunTimeoutSeconds` and succeeds. Skipped when the last probe found `test` not permitted or not available. |
| `Collector:Jobs:WorkItems:IntervalSeconds`, `:Enabled`, `:MaxItemsPerProjectPerRun`, `:Source` | The work items job (F-040): default every 900 seconds, at most 20,000 items read per project per run (at least 200). Per project it refreshes each type's states and their categories (Work Item Type States - List; any process, any names), then asks its `IWorkItemCountSource` to update the counts; the default `WiqlScanCountSource` continues the full pass (WIQL by id, `[System.Id] > last ... ORDER BY [System.Id]`, at most 20,000 ids per query, items read 200 at a time with `errorPolicy=omit`) or, between passes, reads items changed since the last run (`timePrecision=true`); a full pass starts every 24 hours and, at its end, drops the rows it did not see. Then it recomputes the counts table. `Source` (F-044) is `Auto` (the default: Analytics where the last Test connection found the `analytics` area available, else the scan), `Analytics`, or `Wiql`. `AnalyticsCountSource` counts each project with one OData query, `{collection}/{project}/_odata/v2.0/WorkItems?$apply=groupby((WorkItemType, State), aggregate($count as Count))`, writes the same counts table, and marks the project counted in one run; it keeps no per-item rows. The source is stored per project: moving to Analytics drops the scan's rows, moving back starts a fresh full pass. `@odata.nextLink` is followed only under the profile's base URL, and an OData error fails the run with its message (at most 300 characters). A run stops starting new reads at 75% of `Collector:RunTimeoutSeconds`, saves its place, and succeeds. Only id, project, type, state, and changed date are kept. These tables hold the current picture, so they have no time-based retention. Skipped when the last probe found `workItems` not permitted or not available. |
| `Collector:Jobs:Usage:IntervalSeconds`, `:Enabled`, `:MaxItemsPerRun` | The usage job (F-050): default every 900 seconds, per collection and project, four kinds each with its own position (`UsageScans`), the first run looking back 30 days: work items changed (WIQL on `System.ChangedDate`, oldest first, then `System.ChangedBy`, each item's last changer), builds completed (Builds - List in finish order from `minTime`, counted at their queue time, by `requestedFor`), open pull requests created since the last run (`createdBy`; the list's order is not documented, so every open one is read; one opened and closed between runs is missed), and pushes (Pushes - List per repository from `searchCriteria.fromDate`, by `pushedBy`). Counts are added to `UserActivities` per person, project, hour, and kind. `MaxItemsPerRun` (default 5,000, at least 200) caps each kind per project per run; work items and builds continue next run from where they stopped. A failed read skips only that kind for that run. A run stops starting reads at 75% of `Collector:RunTimeoutSeconds` and succeeds. |
| `Collector:Jobs:Platform:IntervalSeconds`, `:Enabled` | The platform job (F-051): default every 60 seconds, per collection. Each run checks that the collection answers with a one-project read (Projects - List, `$top=1`) and stores the check (when, outcome, duration); when it answered, it replaces the list of projects in the `new`, `createPending`, and `deleting` states (Projects - List `stateFilter`), keeping the last list when the server cannot be read. A failed check is recorded, not a failed run. Each run also saves the connection's finished minutes of request totals (below); taking them is atomic, so each is saved once. Skipped for a connection never tested. |
| `Collector:Jobs:Queue:IntervalSeconds`, `:Enabled` | The queue job (F-031): default 30, 10 to 3600. Each run stores one queue snapshot per pool (jobs queued, that is not yet assigned, and running) and the wait of every job request the first time it is seen assigned (queued until assigned, never negative), once per request. |
| `Collector:RunTimeoutSeconds` | A run that takes longer is stopped and recorded as failed (default 120). |
| `Collector:MaxConcurrentRuns` | Runs going on at once across all profiles and jobs (default 4). |

- The scheduler checks every second what is due, per profile, collection, and job. A run still going when the next is due makes that next one skip; the skip is logged and counted (`overlapSkips` in the status).
- Each run has its own database scope and its own CollectorRun record, written at the start and again at the end with an outcome: `succeeded`, `failed`, `stopped` (the collector shut down mid-run), or `skipped` (the job does not apply, for example when the last Test connection found agents and pools not permitted). Errors are the client's secret-free messages; an unexpected exception is recorded by type only. A failed run saves none of its data.
- The agents job reads pools and agents (with the assigned request) through the F-021 client and writes one AgentSnapshot per agent. The collector and Test connection share one circuit breaker per profile.
- `GET /api/collector/status` (Viewer) returns per profile, collection, and job: last start, finish, and success, the last outcome and error, the item count of the last success, the lag in seconds since it, and a state: `never`, `ok`, `late` (no success within 3 intervals), `failing` (the last finished run failed), or `skipped`. Settings shows it on each connection.
- The first run for a new profile comes at the next tick, within a second or two; after that, every interval.
- Request measuring (F-051): every client `AdoClients` builds reports each request to the `PlatformMetrics` singleton through an outermost `MeasuringHandler`: the API area from the URL path (`core`, `distributedtask`, `build`, `wit`, `test`, `git`, `analytics`, or `other`), the outcome (success; client error, a 4xx other than 429; throttled; server error; timeout; network error; or refused by the open circuit breaker), and the duration from the first send to the last answer, retries included. Totals are kept in memory per connection, minute, and area, with latency buckets (50, 100, 250, 500 ms, 1, 2, 5, 10 s, and longer), and the platform job saves finished minutes to `PlatformMinutes`, merging with a stored row. With the collector running on its own (Standalone), the API's own requests (Test connection) are measured but not saved.

### Hosting the collector

By default the collector runs inside the API process (one deployable). That has one important catch on IIS: app pools stop idle sites, which stops the collector. The install guide sets `startMode=AlwaysRunning`, `preloadEnabled=true`, and idle timeout 0. For larger installs, the collector runs as its own worker (Windows service, systemd unit, or container) via `Collector:Mode = Standalone`, and the API runs with `Collector:Mode = Disabled`.

The worker is the same program: `AdoPulse.Api collector`. It reads the same settings (appsettings, environment variables, arguments), needs the same database and the same Data Protection keys (to decrypt saved tokens), and refuses to start unless `Collector:Mode` is `Standalone`, so it and an API in `InProcess` mode never both collect. It runs as a plain process, which suits systemd and containers; running it as a Windows service needs Microsoft.Extensions.Hosting.WindowsServices and arrives with packaging (F-064).

## Data

- Snapshots, not just current state. Agent status, queue depth, and run results are stored over time so trends and percentiles come from our own data.
- Times are stored in UTC. The UI shows local time with relative labels.
- Retention is configurable per table (default 90 days for snapshots, 30 days for any user activity data).
- Migrations run through an explicit command (`AdoPulse.Api migrate`) or an opt-in setting. Never silently at startup in production.

How F-022 implements this (`src/AdoPulse.Data`, `src/AdoPulse.Api/Database`):

| Setting | Meaning |
|---|---|
| `Database:Provider` | `Sqlite`. Validated at startup with a specific error; `SqlServer` is refused until its licensing review (ADR 0005). |
| `ConnectionStrings:AdoPulse` | Runtime connection. Comes only from configuration (for example `ConnectionStrings__AdoPulse`); never logged or echoed in errors. |
| `ConnectionStrings:AdoPulseMigrations` | Optional. Used by `AdoPulse.Api migrate`, so a separate identity can own schema changes. |
| `Database:MigrateOnStartup` | Default `false`. When false and migrations are pending, the app refuses to start and names the migrate command. |
| `Database:Retention:AgentSnapshotDays`, `CollectorRunDays`, `QueueSnapshotDays`, `JobWaitDays`, `CompletedBuildDays`, `RunningBuildDays`, `TestRunDays`, `PullRequestDays`, `AttachmentDays`, `PlatformDays`, `ActivityDays`, `BatchSize` | Defaults 90, 30, 90, 90, 90, 90, 90, 90, 90, 14, 30, 1000 (`ActivityDays` is F-050's user activity; `PlatformDays` is F-051's per-minute request totals and platform checks; `RunningBuildDays` also covers the builds job's capture records; `TestRunDays` is F-042's test runs; `PullRequestDays` is F-043's closed pull requests, open ones being kept while open; `AttachmentDays` is F-041's attachments). A background job purges older rows daily, in batches. |

- `AdoPulseDbContext` is the base type everything depends on; each provider subclass owns a migration set. Today that is `SqliteAdoPulseDbContext` with `Migrations/Sqlite`; a test fails if it lags the model. SQL Server (F-065) and PostgreSQL (F-063) add their own subclass and set.
- SQLite cannot compare or sort `DateTimeOffset` in queries, so times are stored as UTC ticks and read back as UTC.
- `AdoPulse.Api migrate` exits 0 on success (also when nothing is pending) and 1 on failure, printing only the error type, never connection details.
- Tables so far: `AgentSnapshots` and `CollectorRuns`. Each later feature adds its own tables through new migrations for every supported provider.

## Live updates

The hub groups clients by profile and collection. After each collector cycle it sends compact deltas (changed agents, new or updated runs). The client applies them to the TanStack Query cache. If the connection drops, the client reconnects with backoff and falls back to polling, and the header shows the connection state.

## Frontend structure

```
web/src/
  app/            routing, layout, providers, theme
  features/
    agents/       components, hooks, api, tests for one feature
    pipelines/
    ...
  components/ui/  shadcn components (owned by us)
  lib/            api client, generated types, formatting, charts wrapper, preferences
```

API types are generated from the backend OpenAPI document. Responses are also validated with zod at the boundary, so a bad payload shows a clear error instead of a broken chart.

How F-024 implements this:

- The API describes itself with the built-in OpenAPI support (Microsoft.AspNetCore.OpenApi). Every build writes the description to `src/AdoPulse.Api/openapi/v1.json` (Microsoft.Extensions.ApiDescription.Server), which is committed. The build-time run starts the app with a throwaway offline setup (`Documentation/OpenApiDocumentGeneration.cs`) in LocalAccounts mode, so the document covers every endpoint. At run time the document is served only in Development, at `/openapi/v1.json`, and only to signed-in users.
- Every operation has a summary, its response types, the role it requires, and the 401 and 403 answers (`Documentation/OpenApiConventions.cs`). A test fails if an /api endpoint lacks a summary or response types.
- `npm --prefix web run generate:api` turns the document into `web/src/lib/api-types.ts` (openapi-typescript, dev only), also committed. `web/src/lib/api-contract.ts` checks every zod schema the frontend uses against those types at compile time: what the server sends must fit what the frontend reads, so a renamed, removed, or retyped field fails `tsc`. Extra server fields are allowed.
- verify.sh fails when either generated file differs from its committed copy, with the command that regenerates it.
- The API's JSON reads numbers strictly (a number sent as a string is refused), so the document and the generated types say `number`, not `number | string`.

## Hosting modes

| Mode | How |
|---|---|
| IIS | Self-contained publish, ASP.NET Core Module in-process, WebSocket feature enabled, Windows auth on the site, AlwaysRunning settings above |
| Container | Linux image on the chiseled ASP.NET runtime, non-root, read-only filesystem, config through environment variables |
| nginx / Apache | Kestrel as a service, reverse proxy with WebSocket upgrade headers, ForwardedHeaders configured with explicit known proxies |

In every mode the API serves the built SPA from `wwwroot`, so there is one artifact to deploy.

## Azure DevOps endpoints used (Server 2022, api-version 7.0)

| Data | Endpoint |
|---|---|
| Projects | `GET {collection}/_apis/projects` |
| Pools | `GET {collection}/_apis/distributedtask/pools` |
| Agents | `GET {collection}/_apis/distributedtask/pools/{poolId}/agents?includeAssignedRequest=true&includeLastCompletedRequest=true` |
| Job requests (queue) | `GET {collection}/_apis/distributedtask/pools/{poolId}/jobrequests` (not documented on Learn for 7.0; see docs/MOCK-ADO.md Open questions) |
| Builds | `GET {collection}/{project}/_apis/build/builds` with statusFilter, resultFilter, minTime |
| Timeline | `GET {collection}/{project}/_apis/build/builds/{buildId}/timeline` |
| Definitions | `GET {collection}/{project}/_apis/build/definitions` |
| Work items | `POST {collection}/{project}/_apis/wit/wiql`, `GET {collection}/_apis/wit/workitems?ids=` (at most 200), `GET {collection}/_apis/wit/workitems/{id}/updates` (attachments); served by the mock since F-014 |
| Platform checks | `GET {collection}/_apis/projects?$top=1`, and `GET {collection}/_apis/projects?stateFilter=new`, `createPending`, `deleting` (F-051) |
| Analytics | `{collection}/{project}/_odata/v2.0/WorkItems` with a fixed `$apply` (F-044, behind `IWorkItemCountSource`) and `{collection}/{project}/_odata/v4.0-preview/TestResultsDaily` with a fixed `$apply` for flaky tests (F-042; test entities exist only in the preview versions); no api-version, as OData carries its version in the path |
| Project access (F-052) | `GET {collection}/_apis/identities` (Read Identities: `searchFilter`, `filterValue`, `descriptors`, `identityIds`, `queryMembership`), `GET {collection}/_apis/projects/{project}/teams`, and `.../teams/{teamId}/members`; read live by the API host, not the collector |
| User activity (F-050) | Work items' `System.ChangedBy` (WIQL, then `GET {collection}/_apis/wit/workitems?ids=&fields=System.ChangedBy,System.ChangedDate`), builds' `requestedFor`, open pull requests' `createdBy`, and `GET {collection}/{project}/_apis/git/repositories/{repositoryId}/pushes?searchCriteria.fromDate=` (`pushedBy`). The server's own activity log (`_oi`) has no documented API and its databases are undocumented, so AdoPulse links Admins to the page instead of reading it. |

Before using any endpoint not in this table, add it here and to docs/MOCK-ADO.md.

## Dashboard API endpoints

| Endpoint | Policy | Feature |
|---|---|---|
| `GET /api/me` | Viewer; allowed while a password change is required | F-025, F-027 |
| `GET /api/collector/status` | Viewer | F-023 |
| `GET /api/ops/pools?connectionId=&collection=` | Viewer; agent counts per pool (total, online, offline, busy, idle, disabled) from the latest snapshot, with freshness per collection; each pool's baseline version (its most common agent version, the highest on a tie) and how many agents differ; ETag and compression | F-024, F-030 |
| `GET /api/ops/pools/{poolId}/agents?connectionId=&collection=` | Viewer; a pool's agents from the latest snapshot with their current job (pipeline, run, start), last job (result, finish), status-changed time, and version drift (`older` or `newer` than the baseline); `collection` is required when the connection has several; ETag and compression | F-024, F-030 |
| `GET /api/ops/agents?connectionId=&collection=` | Viewer; every agent of each collection's latest snapshot with its collection, pool id, and pool name and the same fields as the pool agents endpoint, version drift judged within the agent's own pool; sorted by pool name, collection, and agent name; with freshness per collection; ETag and compression | F-036 |
| `GET /api/ops/runs/running?connectionId=&collection=&project=` | Viewer; pipeline runs in progress at each collection's latest builds capture, longest running first: project, pipeline, build number, start and elapsed time (to the capture), stages in order with state and result, typical duration (median of the pipeline's last 20 succeeded runs, none with fewer than 3), stuck (elapsed more than twice the typical duration), and a link to the run built from the profile's base URL (`{base}/{collection}/{project}/_build/results?buildId=`); every project seen, for the filter; `project` matches case-insensitively; freshness per collection; ETag and compression | F-032 |
| `GET /api/ops/runs/failed?connectionId=&collection=&project=&definition=&window=&top=&cursor=` | Viewer; failed runs (result `failed`) that finished in the window (`24h`, the default, or `7d`), newest first: project, pipeline, build number, finish time, duration, details (`pending` until the builds job reads the timeline, `read`, or `unavailable`), failing stage, job, and task, the error message, and a link to the run as for running pipelines; `top` runs per page (1 to 200, default 50) and `nextCursor` (an opaque position) for the next page; a summary over the whole window: failed runs, completed runs, failure rate (null when none completed), and the top 5 failing pipelines (with each one's completed runs) and tasks; every project and pipeline with a run that finished in the window, for the filters (one grouped pass over the window gives both); `project` matches case-insensitively and `definition` is a pipeline id; freshness per collection; ETag and compression | F-033 |
| `GET /api/admin/access/projects?connectionId=&collection=` | Admin; read live (Projects - List, cached 5 minutes, the access rate limit): the connection's collections, the chosen one (the first when none is named), and its projects, for the Access page's pickers | F-052 |
| `GET /api/admin/access/project?connectionId=&collection=&project=` | Admin; read live from Azure DevOps (cached in memory 5 minutes, never stored; `RateLimiting:AccessPermitLimit` per user): the project's standard groups (Readers, Contributors, Project Administrators, Build Administrators, found by name with Read Identities `LocalGroupName`) and custom groups (the direct members of `[Project]\Project Valid Users`; `customGroupsListed` false when it names none), each with the access it gives, its direct members (user, azureDevOpsGroup, or adGroup, an AD group listing its own direct members), and how many people it holds expanded (`ExpandedDown`, counted up to 5,000); and each team with its members and team admins; 403 with type `urn:adopulse:problem:ado-not-permitted` when the account may not read identities, 502 for other failures, 404 for an unknown project | F-052 |
| `GET /api/admin/access/person?connectionId=&collection=&search=` or `&id=` | Admin; read live, as above: with `search`, people and AD groups found by Read Identities `General` (at most 20); with `id`, every project that identity reaches, the access (Reader, Contributor, Project Administrator, Build Administrator, Team member, or Custom), the group, and the groups in between, found by walking up direct memberships (at most 5 levels and 500 groups, `truncated` beyond) | F-052 |
| `GET /api/insights/dora?connectionId=&collection=&project=&window=` | Viewer; DORA figures for the window (`30d`, the default, or `90d`) and the one before it, over runs of the pipelines an Admin marked as deployments: deployments (successful runs) and deployments per week; change failure rate (failed and partially succeeded runs over finished runs, canceled runs left out); time to restore (median hours from the first failed run of a streak to the next successful run of the same pipeline; `notRestored` counts failures with no success after them); and pull request cycle time (median hours from creation to completion, named so because lead time for changes needs commit-to-production data AdoPulse does not collect); `status` is `notSetUp` (figures null, cycle time still shown) when no pipeline in scope is marked; no performance bands; freshness from the builds job; ETag | F-060 |
| `GET /api/insights/trends?connectionId=&collection=&project=&weeks=` | Viewer; weekly series (UTC weeks from Monday, `weeks` 4 to 13, default 13, the last the current week): pipeline runs, their success rate (canceled left out) and median duration, deployments and their failure rate, test pass rate (passed over total tests of completed runs), and pull requests opened, completed, and their median cycle time; ETag | F-060 |
| `GET /api/admin/trends/deployment-pipelines?connectionId=` and `PUT` | Admin; every pipeline seen in collected builds (plus marked ones whose runs aged out), whether it is marked as a deployment, and the set's version; `PUT` (antiforgery header) replaces the set with `{ version, pipelines: [{ collection, project, definitionId }] }`, 409 when the version changed since it was loaded, a field error for a pipeline not in the list, and an audit entry `deploymentPipelines.update` naming the marked pipelines | F-060 |
| `GET /api/usage?connectionId=&collection=&project=&window=` | Viewer; counts only, never a name, account, or id: people active in the last 24 hours, 7 days, and 30 days, and for the window (`7d`, the default, or `30d`) people per UTC day, people and actions per kind of activity (`workItem`, `build`, `pullRequest`, `push`), and the busiest hour (most people, then most actions); `project` matches case-insensitively; every project for the filter; freshness per collection is when the job last read through; ETag and compression | F-050 |
| `GET /api/admin/usage/people?connectionId=&collection=&project=&window=` | Admin; each person active in the window, busiest first: display name, account, actions per kind, total, and last active hour, at most 500 (`truncated` when there were more), and `activityLogUrl`, the server's own activity log (`{base URL}/_oi/`) | F-050 |
| `GET /api/platform/health?connectionId=&collection=&window=` | Viewer; how the server answers AdoPulse in the window (`1h`, `24h`, the default, or `7d`): a status, `up`, `degraded`, `down`, or `unknown` (no checks yet), with its reasons (down: the last 3 checks failed or the circuit breaker is open; degraded, over the last 15 minutes: availability under 99%, p95 over 2 seconds, or more than 5% of requests failed); availability (the share of platform checks that succeeded), checks and failed checks, the last successful check, the breaker state (from the latest check); requests, failures (5xx, timeouts, network errors; a 4xx is not counted against the server), error rate, throttled, refused by the breaker, and p50, p95, and longest response time, overall and per API area, with percentiles estimated from the latency buckets and never above the longest seen; a timeline of 5-minute buckets (1-hour for `7d`) ending now; projects in `new`, `createPending`, or `deleting` whose `lastUpdateTime` is more than 30 minutes ago; and the last Test connection's areas; freshness per collection is the latest check; ETag and compression | F-051 |
| `GET /api/insights/attachments?connectionId=&collection=&project=&testCases=&mismatches=&window=` | Viewer; files attached in the window (`7d`, the default, or `30d`): a summary (attachments, total bytes, work items, test cases with new attachments, files whose name does not fit their content, and files not checked yet), per work item type (test cases first), one point per UTC day, and the 50 most recently attached work items (type, title, attachments, bytes, mismatched files, last attach time, up to three files, mismatched ones first and then the newest, each with its name, real type (`null` until checked) and readable type name, and the reason its name does not fit or `null`, and a link built from the profile's base URL, `{base}/{collection}/{project}/_workitems/edit/{id}`, each segment escaped); `testCases=true` keeps test cases only; `mismatches=true` keeps only files whose name does not fit their content; `project` matches case-insensitively; every project for the filter; freshness per collection is when the job last read through; ETag and compression | F-041, F-045 |
| `GET /api/insights/pull-requests?connectionId=&collection=&project=&repository=&window=` | Viewer; open pull requests (drafts counted on their own and never as needing attention): count, age buckets (`under1d`, `1to3d`, `3to7d`, `7to30d`, `over30d`), merge conflicts, waiting on reviewers (no approving, rejecting, or waiting-for-author vote), and changes requested (a rejection or waiting-for-author vote); completed and abandoned in the window (`7d`, the default, or `30d`) with the median and nearest-rank 90th percentile hours to complete; each repository with open, oldest open, and median time to complete; the 20 oldest open pull requests with their review counts and a link built from the profile's base URL (`{base}/{collection}/{project}/_git/{repository}/pullrequest/{id}`, each segment escaped); every project and repository for the filters; `project` and `repository` match case-insensitively; freshness per collection is when the job last read the open pull requests; ETag and compression | F-043 |
| `GET /api/insights/tests?connectionId=&collection=&project=&definition=&window=` | Viewer; test runs completed in the window (`7d`, the default, or `30d`): a summary (runs, tests, passed, failed, not applicable, and the pass rate: passed out of total minus not applicable, null when none count), each pipeline worst first, one trend point per UTC day (null rate without runs), flaky tests of that window (`available` false without Analytics; at most 100 listed, most failures first, with flakiness = failures out of results, and the server's own flaky marks), and every project and pipeline with runs in the window for the filters; `project` matches case-insensitively; `definition` is a pipeline id, matched to flaky tests by the names its runs carried; freshness per collection is when the tests job last read up to its own time; ETag and compression | F-042 |
| `GET /api/insights/work-items?connectionId=&collection=&project=` | Viewer; work item counts by project, type, and state with each state's category, totals per category for each type, project, and overall (known categories Proposed, InProgress, Resolved, Completed, Removed in that order, then any other the server sent; a state with no category on record is `Unknown`), every project name for the filter, `complete` (false until every project's first full pass has finished) and `scanned` (items read by passes still running), freshness per collection; read from the counts table; `source` per project (`wiql` or `analytics`) and overall (`mixed` when they differ, null with no project shown, F-044); ETag and compression | F-040 |
| `GET /api/ops/queue?connectionId=&collection=` | Viewer; per pool, jobs queued and running from the latest queue snapshot, the oldest queued time and the longest wait at that snapshot, with freshness per collection (the queue job's state); ETag and compression | F-031 |
| `GET /api/ops/queue/waits?connectionId=&collection=&range=&poolId=` | Viewer; job waits per time slice with the job count and p50 and p95 (nearest rank; null for an empty slice), plus totals over the range. `range` is `1h`, `6h`, `24h` (default), or `7d`, with 5-minute, 15-minute, 1-hour, or 6-hour slices aligned to the UTC clock; the window ends with the slice that holds now. Any other range is a 400 field error. `poolId` needs `collection` when the connection has several; ETag and compression | F-031 |
| `GET /openapi/v1.json` | Development only, signed-in users | F-024 |
| `GET /api/connections` (id and name) | Viewer | F-020 |
| `GET /api/admin/connections`, `GET /api/admin/connections/{id}` | Admin | F-020 |
| `POST /api/admin/connections`, `PUT /api/admin/connections/{id}`, `DELETE /api/admin/connections/{id}?version=` | Admin, antiforgery header; body at most 64 KB (413 beyond); updates and deletes need the loaded `version` (409 when stale) | F-020 |
| `POST /api/admin/connections/{id}/test` | Admin, antiforgery header, own rate limit per user; runs the capability probe and saves the result; a failed probe is a 200 whose body says why | F-021 |
| `GET /health/live`, `GET /health/ready` | anonymous (probes only) | F-025 |
| `POST /api/auth/sign-in` | anonymous, LocalAccounts mode only; antiforgery header; own rate limit per client IP | F-027 |
| `POST /api/auth/sign-out`, `POST /api/me/password` | Viewer, LocalAccounts mode only; antiforgery header; allowed while a password change is required; the password change shares sign-in's rate limit and lockout | F-027 |
| `GET /api/admin/users`, `GET /api/admin/users/{id}` | Admin, LocalAccounts mode only | F-027 |
| `POST /api/admin/users`, `PUT /api/admin/users/{id}`, `POST /api/admin/users/{id}/password`, `DELETE /api/admin/users/{id}?version=` | Admin, LocalAccounts mode only; antiforgery header; changes need the loaded `version` (409 when stale); self-protection and last-Admin refusals are 409 | F-027 |

## Configuration

Standard ASP.NET Core configuration (appsettings, environment variables, command line). Every options class is validated at startup (`ValidateDataAnnotations` plus custom validators, `ValidateOnStart`), so a bad config fails fast with a clear message instead of failing later at 3 a.m.
