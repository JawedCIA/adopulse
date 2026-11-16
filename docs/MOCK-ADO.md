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

- `GET {collection}/_apis/projects` with `$top`, `continuationToken`, `stateFilter`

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
- `GET {collection}/{project}/_apis/build/builds/{buildId}/timeline`

Build `status`: `notStarted`, `inProgress`, `cancelling`, `postponed`, `completed`.
Build `result`: `succeeded`, `partiallySucceeded`, `failed`, `canceled` (null until completed).
Timeline record `type`: `Stage`, `Phase`, `Job`, `Task`, linked through `parentId`.
Timeline record `state`: `pending`, `inProgress`, `completed`.

### Work items

- `POST {collection}/{project}/_apis/wit/wiql`
- `GET {collection}/_apis/wit/workitems?ids=...&fields=...&$expand=relations` (max 200 IDs)
- `GET {collection}/_apis/wit/workitems/{id}/updates`

Supported WIQL subset (anything else returns a clear 400):

```
SELECT [System.Id] FROM WorkItems
WHERE <condition> [AND <condition> ...]
[ORDER BY <field> [ASC|DESC]]
```

Conditions on `System.TeamProject`, `System.WorkItemType`, `System.State`, `System.CreatedDate`, `System.ChangedDate`, `System.AttachedFileCount`, with operators `=`, `<>`, `>`, `>=`, `<`, `<=`, `IN`, and the macros `@project`, `@today`, `@today - N`. Results over 20,000 return the ADO-style error.

Attachments appear as relations with `rel: "AttachedFile"` and `attributes.resourceCreatedDate`, and as relation additions in work item updates.

## Simulation engine

### Principles

- Uses `TimeProvider` everywhere. Tests use a fake time provider and advance time explicitly. No `DateTime.UtcNow` or `Task.Delay` in engine logic.
- Seeded random source. Same scenario plus same seed gives identical results.
- State changes happen in ticks. API reads take a consistent snapshot; they never see half-updated state.

How F-011 implements this (`src/AdoPulse.MockAdo/Simulation/`):

- The world moves in fixed steps of `stepSeconds` (default 5). Simulated now is the start time plus elapsed real time plus anything added with `/_mock/advance`, and every whole step that is due gets applied. The state therefore depends only on scenario, seed, start time, and elapsed simulated time: advancing one hour at once equals advancing 30 minutes twice.
- Randomness comes from `SimulationRandom`, a SplitMix64 generator written out in the code, so a seed gives the same sequence on every .NET version.
- Each step is a chain of `ISimulationStep` implementations, pure functions of the state and the random source (F-012 adds agents and jobs, F-013 builds).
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

JSON files in `src/AdoPulse.MockAdo/Scenarios/`, embedded in the mock and loaded by name only (never by path). They are validated on load: unknown properties, missing fields, negative counts, rates outside 0 to 1, outcome rates that do not sum to 1, duplicate names, and bad latency ranges are all reported together, each with its field path (for example `collections[0].pools[1].agents`). Beyond the example below, these are optional: `stepSeconds` (1 to 3600, default 5), per collection `historicalBuilds` (default 0), `jobMinutes` ([minimum, maximum] from 1 to 1440, default [3, 15]) and `agentDisableChancePerHour` (default 0), per pool `osDescription` (default `Linux`), and `chaos.dropRate` (default 0).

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
