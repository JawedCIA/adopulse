# FEATURES.md

The feature ledger. Every piece of work maps to an entry here, and verify.sh checks this file on every run.

## How the ledger works

Each feature uses exactly this format:

```
## F-000: Short title
- Status: planned
- Phase: 0
- Acceptance:
  - [ ] A concrete, testable statement
- Evidence:
  - test: tests/Project.Tests/SomeTests.cs::Method_name_or_test_title
- Notes: optional free text
```

**Status values:** `planned`, `in-progress`, `done`, `deferred`.

**Rules enforced by verify.sh:**

- IDs are unique and look like `F-` plus three digits.
- A `done` feature has every acceptance box ticked and at least one Evidence entry.
- Every Evidence entry points to a file that exists and contains the named test.
- `TODO(F-xxx)` and `NotImplementedException("F-xxx")` must reference a feature that exists and is not `done`.
- More than two `in-progress` features produces a warning.

**Rules for agents:** criteria are refined and approved at `/feature-start`, before any code. Criteria are never rewritten afterwards to match what was built. Entries marked "refine at start" are placeholders for scope, not a spec.

---

# Phase 0: Foundation

## F-001: Backend solution skeleton and build gate
- Status: done
- Phase: 0
- Acceptance:
  - [x] AdoPulse.slnx contains the six src projects from the repository map in AGENTS.md, one test project per src project (tests/AdoPulse.<Name>.Tests), and tests/AdoPulse.Architecture.Tests
  - [x] Directory.Build.props sets net10.0, nullable, implicit usings, TreatWarningsAsErrors, AnalysisLevel latest-recommended, and deterministic builds, and no project file overrides them
  - [x] Directory.Packages.props enables central package management and no project file sets a package version; every project has a committed packages.lock.json and restore succeeds in locked mode
  - [x] nuget.config clears inherited package sources, lists a single source, and maps every package to it with packageSourceMapping
  - [x] Architecture tests enforce the full dependency table in docs/ARCHITECTURE.md: each src project references only the projects it may, MockAdo references nothing in src, and test projects never reference other test projects; a violation fails with a message naming both projects
  - [x] The reference checker is itself tested against a fixture with a forbidden reference, proving it reports violations
  - [x] `./verify.sh` passes in the dev container on the skeleton
- Evidence:
  - test: tests/AdoPulse.Architecture.Tests/SolutionTests.cs::Solution_contains_exactly_the_expected_projects
  - test: tests/AdoPulse.Architecture.Tests/SolutionTests.cs::Every_project_file_on_disk_is_in_the_solution
  - test: tests/AdoPulse.Architecture.Tests/BuildSettingsTests.cs::Directory_build_props_sets_required_properties
  - test: tests/AdoPulse.Architecture.Tests/BuildSettingsTests.cs::No_project_overrides_shared_build_properties
  - test: tests/AdoPulse.Architecture.Tests/PackageManagementTests.cs::Directory_packages_props_enables_central_package_management
  - test: tests/AdoPulse.Architecture.Tests/PackageManagementTests.cs::No_project_sets_a_package_version
  - test: tests/AdoPulse.Architecture.Tests/PackageManagementTests.cs::Every_project_has_a_lock_file
  - test: verify.sh::restore (locked mode)
  - test: tests/AdoPulse.Architecture.Tests/NugetConfigTests.cs::Nuget_config_clears_sources_and_maps_every_package_to_one_source
  - test: tests/AdoPulse.Architecture.Tests/DependencyRuleTests.cs::Src_projects_reference_only_allowed_projects
  - test: tests/AdoPulse.Architecture.Tests/DependencyRuleTests.cs::Every_src_project_has_a_dependency_rule
  - test: tests/AdoPulse.Architecture.Tests/DependencyRuleTests.cs::MockAdo_references_nothing_in_src
  - test: tests/AdoPulse.Architecture.Tests/DependencyRuleTests.cs::Test_projects_never_reference_test_projects
  - test: tests/AdoPulse.Architecture.Tests/ReferenceCheckerTests.cs::Checker_reports_forbidden_reference_with_both_project_names
  - test: tests/AdoPulse.Architecture.Tests/ReferenceCheckerTests.cs::Checker_reports_mock_referencing_the_client
  - test: tests/AdoPulse.Architecture.Tests/ReferenceCheckerTests.cs::Checker_reports_project_without_a_dependency_rule
  - test: tests/AdoPulse.Architecture.Tests/ReferenceCheckerTests.cs::Checker_reports_test_project_referencing_another_test_project
  - test: tests/AdoPulse.Architecture.Tests/ReferenceCheckerTests.cs::Checker_reports_nothing_for_allowed_references
  - test: tests/devenv/smoke.sh::test_verify_passes_in_container
- Notes: Test packages: xunit.v3.mtp-off 4.0.3 (Apache-2.0, chosen over xunit.v3 to keep Microsoft.Testing.Platform telemetry and Application Insights out of the tree), xunit.runner.visualstudio 4.0.1 (Apache-2.0), Microsoft.NET.Test.Sdk 18.12.0 (MIT). Collector is a class library; a standalone worker host is F-023. The six per-project test projects are empty until their features add tests.

## F-002: Frontend skeleton and app shell
- Status: planned
- Phase: 0
- Acceptance:
  - [ ] Vite + React + TypeScript strict project in web/ with lint, typecheck, test, and build npm scripts
  - [ ] Tailwind and shadcn/ui set up with light and dark themes following the OS setting, with a manual toggle
  - [ ] App shell with sidebar navigation, header with connection selector placeholder, and a routed empty page per planned area
  - [ ] No runtime request leaves the origin: fonts and icons are bundled, verified by a test that scans the build output for external URLs
  - [ ] Shell passes an automated accessibility check (axe) with no serious violations
- Evidence:

## F-003: One-command local environment
- Status: planned
- Phase: 0
- Acceptance:
  - [ ] `docker compose up` starts mock ADO, database, API, and web with health checks and correct start order
  - [ ] `.env.example` documents every variable; real `.env` is gitignored
  - [ ] Containers run as non-root
  - [ ] README quick start works from a clean clone
- Evidence:

## F-004: Containerized dev toolchain
- Status: done
- Phase: 0
- Acceptance:
  - [x] `docker compose -f compose.dev.yaml run --rm dev ./verify.sh` runs the full gate inside a container; the host needs only Docker and git
  - [x] Dev image provides the .NET 10 SDK, Node LTS, and gitleaks, each pinned to an exact version declared once in the Dockerfile; verify.sh inside the container reports no "not installed" warning for gitleaks
  - [x] Source is bind-mounted; bin/, obj/, web/node_modules, and the NuGet and npm caches live in named volumes so a second run reuses them and the Windows working tree gets no build output
  - [x] Container runs as a non-root user; the image contains no repo files and no secrets (.dockerignore excludes everything except the Dockerfile's inputs)
  - [x] A smoke test checks tool versions, the non-root user, and that verify.sh passes in the container
  - [x] CLAUDE.md, docs/KICKOFF.md, and README document the container workflow as the default way to build
- Evidence:
  - test: tests/devenv/smoke.sh::test_verify_passes_in_container
  - test: tests/devenv/smoke.sh::test_tools_match_pinned_versions
  - test: tests/devenv/smoke.sh::test_each_version_is_declared_once
  - test: tests/devenv/smoke.sh::test_gitleaks_is_used_by_verify
  - test: tests/devenv/smoke.sh::test_caches_and_node_modules_are_volumes
  - test: tests/devenv/smoke.sh::test_build_output_stays_out_of_working_tree
  - test: tests/devenv/smoke.sh::test_build_output_persists_between_runs
  - test: tests/devenv/smoke.sh::test_runs_as_non_root
  - test: tests/devenv/smoke.sh::test_image_contains_no_repo_files
  - test: tests/devenv/smoke.sh::test_dockerfile_has_no_copy_or_add
  - test: tests/devenv/smoke.sh::test_docs_describe_container_workflow
- Notes: Dev-only. The product stack (mock-ado, db, api, web) stays in F-003, in a separate compose.yaml, after the mock exists. Approved dependencies (all MIT): mcr.microsoft.com/dotnet/sdk:10.0.404-noble, Node.js 26.13.1 (Active LTS), gitleaks 8.30.1; tarballs are SHA256-pinned in deploy/dev/Dockerfile. Run tests/devenv/smoke.sh on the host; it is not part of verify.sh because it needs Docker on the host.

# Phase 1: Mock Azure DevOps Server

## F-010: Mock ADO host and protocol conventions
- Status: planned
- Phase: 1
- Acceptance:
  - [ ] Routes are collection-scoped (`/{collection}/_apis/...` and `/{collection}/{project}/_apis/...`) exactly like ADO Server
  - [ ] Missing or unsupported api-version returns an ADO-style error body and status code as described in docs/MOCK-ADO.md
  - [ ] List responses use the `{ "count", "value" }` envelope; paging uses the `x-ms-continuationtoken` response header and `continuationToken` query parameter
  - [ ] Requests without valid credentials get 401; Basic auth with a configured PAT succeeds
  - [ ] Enums serialize as camelCase strings and dates as ISO 8601 UTC, matching the 7.0 spec
- Evidence:

## F-011: Simulation engine core
- Status: planned
- Phase: 1
- Acceptance:
  - [ ] Engine uses TimeProvider and a seeded random source so a scenario with the same seed produces identical state
  - [ ] Scenarios load from JSON files (default, large, chaos) and are validated on load with clear errors
  - [ ] `/_mock/reset`, `/_mock/advance?seconds=N`, and `/_mock/scenario` control endpoints exist only in the mock and require the mock admin key
  - [ ] Engine state is thread-safe under concurrent API reads during ticks
- Evidence:

## F-012: Mock projects, pools, and agents
- Status: planned
- Phase: 1
- Acceptance:
  - [ ] `GET _apis/projects` with paging
  - [ ] `GET _apis/distributedtask/pools` and `GET _apis/distributedtask/pools/{id}/agents` honoring includeAssignedRequest and includeLastCompletedRequest
  - [ ] `GET _apis/distributedtask/pools/{id}/jobrequests` reflecting queued and running jobs from the simulation
  - [ ] Agents go offline and online, get disabled, and pick up jobs according to the scenario
  - [ ] Unknown pool or project returns the ADO-style 404 error
- Evidence:

## F-013: Mock builds, definitions, and timelines
- Status: planned
- Phase: 1
- Acceptance:
  - [ ] `GET {project}/_apis/build/definitions` and `GET {project}/_apis/build/builds` with statusFilter, resultFilter, minTime, maxTime, definitions, $top, and continuation
  - [ ] `GET {project}/_apis/build/builds/{id}/timeline` returns Stage, Phase, Job, and Task records with correct parent links, state, and result
  - [ ] Builds move through notStarted, inProgress, completed with succeeded, partiallySucceeded, failed, and canceled outcomes per scenario rates
  - [ ] Nullable fields (startTime, finishTime, result) are null exactly when the real API would leave them empty
- Evidence:

## F-014: Mock work items, WIQL, and attachments
- Status: planned
- Phase: 1
- Acceptance:
  - [ ] `POST {project}/_apis/wit/wiql` supports the documented subset in docs/MOCK-ADO.md and rejects anything else with a clear error
  - [ ] `GET _apis/wit/workitems?ids=` enforces the 200 ID limit like the real API
  - [ ] Work item updates include AttachedFile relation additions with resourceCreatedDate
  - [ ] Seed data covers Bug, Task, User Story, Feature, Epic, Test Case with realistic state distributions
- Evidence:

## F-015: Mock failure injection
- Status: planned
- Phase: 1
- Acceptance:
  - [ ] Configurable latency, 429 with Retry-After, 503, and connection drops per route pattern
  - [ ] Chaos scenario enables all of them at once
- Evidence:

## F-016: Mock service hook emitter
- Status: planned
- Phase: 1
- Acceptance:
  - [ ] Emits build.complete, stage state changed, workitem.created, and workitem.updated payloads to configured URLs
  - [ ] Payload shapes follow Microsoft's service hooks event reference and are covered by fixture tests
  - [ ] Failed deliveries are retried with backoff and never block the simulation
- Evidence:

## F-017: Contract tests and fixtures
- Status: planned
- Phase: 1
- Acceptance:
  - [ ] Each mock endpoint has a contract test comparing its response to a fixture derived from the 7.0 spec
  - [ ] The same contract tests can run against recorded real responses from a folder, for validation inside the target network
  - [ ] A sanitizer script strips names, emails, URLs, and tokens from recorded responses
- Evidence:

# Phase 2: Core platform

## F-020: Connection profiles and secret protection
- Status: planned
- Phase: 2
- Acceptance:
  - [ ] Profiles hold base URL, collection or organization, api-version, auth mode, and enabled capabilities
  - [ ] Base URL must be https except for the mock in Development; validation errors are specific
  - [ ] Secrets are encrypted with ASP.NET Data Protection, are write-only through the API, and never appear in logs
  - [ ] Admin-only CRUD with an audit log entry for every change
- Evidence:

## F-021: Typed ADO client with resilience and capability probe
- Status: planned
- Phase: 2
- Acceptance:
  - [ ] Typed HttpClient per profile with timeout, retry with jitter, circuit breaker, and Retry-After support
  - [ ] Handles continuation tokens transparently through an async enumerable
  - [ ] Supports Windows Integrated auth and PAT; outbound host allowlist enforced
  - [ ] Capability probe records which areas the instance supports and the UI hides what is unavailable
  - [ ] Deserialization tolerates unknown fields and nulls, verified against chaos fixtures
- Evidence:

## F-022: Storage and migrations
- Status: planned
- Phase: 2
- Acceptance:
  - [ ] DbContext with snapshot tables for agents, queue, pipeline runs, stages, and collector runs
  - [ ] Separate migrations for SQL Server and SQLite, applied by an explicit command, not at app startup by default
  - [ ] Retention job deletes snapshots older than the configured window
- Evidence:

## F-023: Collector scheduler
- Status: planned
- Phase: 2
- Acceptance:
  - [ ] Jobs run on configurable intervals per data type and never overlap with themselves
  - [ ] Each run records start, end, items, and errors; collector lag is exposed through the API
  - [ ] One failing profile or collection never stops the others
  - [ ] Collector can run in-process or as a standalone worker by configuration
- Evidence:

## F-024: Dashboard API and typed frontend contract
- Status: planned
- Phase: 2
- Acceptance:
  - [ ] Read endpoints for the Ops board, documented with built-in OpenAPI
  - [ ] TypeScript types generated from OpenAPI and a check that fails if they are out of date
  - [ ] ETag support and response compression on read endpoints
- Evidence:

## F-025: Authentication, authorization, and security headers
- Status: planned
- Phase: 2
- Acceptance:
  - [ ] Negotiate (Windows) auth and a Development-only local mode that refuses to start outside Development
  - [ ] Viewer, Operator, and Admin policies mapped from configured groups; every endpoint has an explicit policy
  - [ ] CSP, HSTS, X-Content-Type-Options, frame-ancestors, Referrer-Policy set as in docs/SECURITY.md
  - [ ] Rate limiting on API and hub endpoints
- Evidence:

## F-026: Live updates over SignalR
- Status: planned
- Phase: 2
- Acceptance:
  - [ ] Hub pushes agent, queue, and run deltas after each collector cycle
  - [ ] Client reconnects with backoff and falls back to polling; UI shows connection state
- Evidence:

# Phase 3: Ops board

## F-030: Agents and pools board
- Status: planned
- Phase: 3
- Acceptance:
  - [ ] Per-pool summary of online, offline, busy, idle, and disabled agents
  - [ ] Agent table with status, version, current job, last job result, and time offline
  - [ ] Version drift highlighted against the most common version in the pool
- Evidence:

## F-031: Queue depth and wait time
- Status: planned
- Phase: 3
- Acceptance:
  - [ ] Live queued-jobs count per pool and a wait time chart (p50, p95) over a selectable range
- Evidence:

## F-032: Running pipelines with stage progress
- Status: planned
- Phase: 3
- Acceptance:
  - [ ] List of running runs with a stage strip showing each stage state
  - [ ] Elapsed time versus typical duration, with stuck runs flagged
- Evidence:

## F-033: Failed pipelines
- Status: planned
- Phase: 3
- Acceptance:
  - [ ] Failures in the last 24 hours and 7 days with failing stage and task, filterable by project and definition
  - [ ] Deep link to the run in Azure DevOps
- Evidence:

## F-034: Data freshness indicators
- Status: planned
- Phase: 3
- Acceptance:
  - [ ] Every widget shows "as of" time and turns to a warning state when collector lag exceeds its threshold
- Evidence:

# Phase 4 and later (refine at start)

## F-040: Work item statistics
- Status: planned
- Phase: 4
- Acceptance:
  - [ ] Refine at start: counts by type and state per project, using Analytics OData behind an interface
- Evidence:

## F-041: Recently attached work items and test cases
- Status: planned
- Phase: 4
- Acceptance:
  - [ ] Refine at start
- Evidence:

## F-042: Test pass rate and flaky tests
- Status: planned
- Phase: 4
- Acceptance:
  - [ ] Refine at start
- Evidence:

## F-043: Pull request health
- Status: planned
- Phase: 4
- Acceptance:
  - [ ] Refine at start
- Evidence:

## F-050: Usage and active users (on-prem activity log)
- Status: planned
- Phase: 5
- Acceptance:
  - [ ] Refine at start: aggregated by default, named detail for Admin only, configurable retention
- Evidence:

## F-051: Server platform health
- Status: planned
- Phase: 5
- Acceptance:
  - [ ] Refine at start
- Evidence:

## F-060: Trends and DORA metrics
- Status: planned
- Phase: 6
- Acceptance:
  - [ ] Refine at start
- Evidence:

## F-061: Alerting
- Status: planned
- Phase: 6
- Acceptance:
  - [ ] Refine at start
- Evidence:

## F-062: Azure DevOps Services support
- Status: planned
- Phase: 6
- Acceptance:
  - [ ] Refine at start: api-version 7.1, PAT and Entra ID auth, capability differences
- Evidence:

## F-063: PostgreSQL provider
- Status: planned
- Phase: 6
- Acceptance:
  - [ ] Refine at start
- Evidence:

## F-064: Packaging for IIS, container, and reverse proxy
- Status: planned
- Phase: 6
- Acceptance:
  - [ ] Refine at start: self-contained publish, IIS web.config, Docker images, nginx and Apache examples, install guide
- Evidence:
