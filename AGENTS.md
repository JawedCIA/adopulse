# AGENTS.md

Rules for any AI coding agent (and any human) working in this repository. They are short on purpose. Follow them exactly.

## What we are building

AdoPulse is a self-hosted analytics and monitoring dashboard for Azure DevOps Server 2022, designed to also work with Azure DevOps Services. It shows agent health across pools, queue depth and wait times, running pipelines with stage progress, failed runs, work item and test statistics, usage, and platform health.

Anyone should be able to install it, configure a connection to their Azure DevOps instance, and use it. It runs on IIS, in a container, or behind nginx/Apache, on Windows or Linux.

## The golden rules

1. **FEATURES.md is the source of truth.** No code without a feature ID. If the work isn't in the ledger, propose an entry and wait for approval.
2. **Done means verified.** A feature is `done` only when every acceptance criterion is ticked, each has test evidence, and `./verify.sh` passes. Never report something as working that you did not run.
3. **No silent gaps.** No placeholder logic, fake return values, or commented-out code presented as finished. Unfinished work is marked `TODO(F-xxx)` or `throw new NotImplementedException("F-xxx")` against a feature that is not `done`. verify.sh enforces this.
4. **Report honestly.** If a test fails, a step was skipped, or you're unsure, say so plainly in your summary. Never weaken, skip, or delete a test to make the gate pass.
5. **Tests first for logic.** Write the failing test, then the code. UI components need at least a render test for each state (loading, empty, error, data).
6. **Small, focused changes.** One feature per branch and per session. Don't refactor unrelated code while you're in there; propose it as a new feature instead.
7. **No new dependencies without approval.** Ask first and give: package name, version, license, why the standard library or an existing package isn't enough. This app ships into an air-gapped network where every package has to be imported and vetted.
8. **Never talk to a real Azure DevOps instance.** Use the mock. ADO response shapes come from Microsoft's official REST specs, not from memory: api-version 7.0 is the baseline (see docs/MOCK-ADO.md), and a newer version (7.1 and later) is used only from its own Microsoft Learn reference, with its own fixtures and mock routes (F-062).
9. **Security rules are not optional.** See the non-negotiables below and docs/SECURITY.md.
10. **Keep docs true.** If you change behavior, config, an endpoint, or a decision, update the matching doc in the same change.

## Session workflow

1. `/feature-start F-xxx`: read the ledger entry and relevant docs, confirm the acceptance criteria are concrete, set status to `in-progress`.
2. Plan. For non-trivial work, show the plan and wait.
3. Build in small steps: test, code, `./verify.sh --quick`.
4. `/feature-done F-xxx`: run the full `./verify.sh`, tick criteria, add evidence, set status to `done`, summarize.
5. Commit with a message like `feat(F-012): pools and agents endpoints in mock ADO`.

At most two features may be `in-progress` at once.

## Definition of done

- All acceptance criteria in FEATURES.md are ticked, and each maps to at least one test listed under Evidence.
- `./verify.sh` (full mode) passes with no new warnings.
- No `TODO` or `NotImplementedException` remains that references this feature.
- Every UI element handles loading, empty, error, and stale-data states.
- Docs are updated where behavior or configuration changed.
- The summary to the user lists what was built, what was tested, and anything left out.

## Stack (do not change without an ADR)

| Area | Choice |
|---|---|
| Backend | .NET 10 (LTS), ASP.NET Core minimal APIs, C# with nullable enabled |
| Data | EF Core; SQLite now, SQL Server after a licensing review (ADR 0005), PostgreSQL later |
| Live updates | SignalR |
| Frontend | React 19, TypeScript (strict), Vite |
| UI | Tailwind CSS, shadcn/ui components (copied into the repo) |
| Data fetching | TanStack Query; tables with TanStack Table |
| Charts | Apache ECharts (modular imports from `echarts/core`) |
| Validation | Options validation on the backend, zod at the API boundary in the frontend |
| Tests | xUnit, WebApplicationFactory; Vitest, Testing Library, MSW |

## Repository map

```
src/
  AdoPulse.Api/           ASP.NET Core host: dashboard API, SignalR hubs, auth, serves the built SPA
  AdoPulse.Collector/     Background collection jobs (hosted in Api by default)
  AdoPulse.Core/          Domain models and interfaces, no I/O
  AdoPulse.AzureDevOps/   Typed ADO REST client, DTOs, capability probe
  AdoPulse.Data/          EF Core DbContext, migrations per provider
  AdoPulse.MockAdo/       Fake Azure DevOps Server with a simulation engine
web/                      React frontend
tests/                    One test project per src project, plus fixtures/
deploy/                   Dockerfiles, compose, IIS notes
docs/                     Architecture, security, mock spec, conventions, ADRs
```

## Commands

Run these inside the dev container (F-004), e.g. `docker compose -f compose.dev.yaml run --rm dev ./verify.sh`:

```
./verify.sh              full quality gate (run before claiming done)
./verify.sh --quick      fast inner loop
./verify.sh --offline    skip checks that need internet
dotnet test              backend tests
npm --prefix web test    frontend tests
docker compose up        full local stack against the mock (after F-003)
```

## Security non-negotiables

- No secrets in code, config files, logs, test fixtures, or the frontend. Secrets are encrypted at rest and never returned by any API.
- TLS certificate validation is never disabled. Internal CAs are trusted through configuration, not by bypassing validation.
- Outbound HTTP goes only to hosts in a configured connection profile.
- All SQL is parameterized. WIQL and OData queries are built with escaping helpers, never string concatenation of user input.
- Every endpoint requires authentication and an explicit authorization policy. No anonymous endpoints except health probes, the web app's files and its `index.html` fallback (no data, GET and HEAD only; ADR 0007), and, in LocalAccounts mode only, `POST /api/auth/sign-in` (F-027).
- The frontend never stores tokens, never uses `dangerouslySetInnerHTML`, `eval`, or inline scripts.
- Errors returned to clients are ProblemDetails without stack traces or internal details outside Development.

## Things not to do

- Don't invent ADO fields or enum values. If the spec doesn't show it, ask.
- Don't add a CDN link, external font, analytics script, or any runtime internet dependency.
- Don't edit FEATURES.md acceptance criteria to match what you built. If the criteria were wrong, say so and propose a change.
- Don't mark a feature `done` because "the code is written". Done means verified.
