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

## Delivery order

Agreed on 2026-11-14: the shortest path to a live, visible Ops board, so the UI can be reviewed early. Work goes in this order; ID numbers are not the order.

1. F-011 simulation engine core
2. F-012 mock projects, pools, and agents
3. F-022 storage and migrations
4. F-025 authentication, authorization, and security headers
5. F-020 connection profiles and secret protection (UI checkpoint: connection selector and Settings against the mock)
6. F-027 local accounts with username and password (added 2026-11-15, so the app works outside a Windows domain)
7. F-021 typed ADO client with resilience and capability probe
8. F-023 collector scheduler
9. F-024 dashboard API and typed frontend contract
10. F-030 agents and pools board

After that: F-003 (local environment), the remaining mock features (F-013 to F-017), and the rest of the Ops board, ordered when F-030 is done.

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
- Status: done
- Phase: 0
- Acceptance:
  - [x] Vite + React 19 + TypeScript project in web/ with `lint`, `typecheck`, `test` (vitest run), and `build` scripts; tsconfig has strict, noUncheckedIndexedAccess, and exactOptionalPropertyTypes; ESLint flat config with typescript-eslint, react-hooks, and jsx-a11y; `@/` alias for src/
  - [x] Tailwind and shadcn/ui themed from assets/brand/brand-tokens.css; the theme follows the OS by default and a header toggle switches System, Light, and Dark, persisted only through src/lib/preferences.ts and applied before first paint without an inline script
  - [x] Text and UI color pairs meet WCAG AA (4.5:1 text, 3:1 UI elements) in both themes, verified by a test that computes the ratios
  - [x] App shell with the AdoPulse logo, sidebar navigation, and a header with a disabled connection selector reading "No connections configured" until F-020; one routed page per planned area (Overview, Agents, Queue, Pipelines, Failures, Work items, Tests, Pull requests, Usage, Platform, Settings), each with a calm empty state saying what will appear there
  - [x] Unknown routes show a not-found page with a link home; a page that throws shows an error state with a retry action instead of a blank screen
  - [x] Inter, icons, and favicons are bundled; a test on the production build fails on any external URL in HTML or CSS, on any external URL in JS outside a reviewed allowlist, and on any inline script or style in index.html, so the CSP in docs/SECURITY.md holds
  - [x] Every page passes an automated axe check (no serious or critical violations) in light and dark themes; the shell has a skip link and visible focus and is fully usable by keyboard
  - [x] `./verify.sh` passes in the dev container with the frontend checks running
- Evidence:
  - test: web/src/test/project-config.test.ts::defines the npm scripts verify.sh runs
  - test: web/src/test/project-config.test.ts::enables strict TypeScript with the extra safety flags
  - test: web/src/test/project-config.test.ts::lints with typescript-eslint, react-hooks, and jsx-a11y
  - test: web/src/app/brand-assets.test.ts::is identical to assets/brand/
  - test: web/src/components/theme-toggle.test.tsx::starts on System and follows the OS setting
  - test: web/src/components/theme-toggle.test.tsx::tracks OS changes while on System
  - test: web/src/components/theme-toggle.test.tsx::switches to Dark and persists the choice
  - test: web/src/components/theme-toggle.test.tsx::keeps an explicit Light choice when the OS turns dark
  - test: web/src/components/theme-toggle.test.tsx::restores the stored preference on the next visit
  - test: web/src/components/theme-toggle.test.tsx::can be operated with the keyboard
  - test: web/src/lib/preferences.test.ts::falls back to system when storage is unavailable
  - test: web/src/app/theme-init.test.ts::uses the same storage key as preferences.ts
  - test: web/src/app/theme-init.test.ts::is loaded as an external, render-blocking script before the app
  - test: web/src/app/theme-init.test.ts::applies a stored dark preference over a light OS
  - test: verify.sh::browser storage only through web/src/lib/preferences.ts
  - test: web/src/app/contrast.test.ts::meets 4.5:1
  - test: web/src/app/contrast.test.ts::meets 3:1
  - test: web/src/app/contrast.test.ts::flags bright teal on white as failing
  - test: web/src/app/app-shell.test.tsx::shows the AdoPulse logo for the light theme
  - test: web/src/app/app-shell.test.tsx::has a sidebar link for every planned area, in order
  - test: web/src/app/app-shell.test.tsx::shows a disabled connection selector until connections exist
  - test: web/src/app/app-shell.test.tsx::page with an empty state
  - test: web/src/app/errors.test.tsx::shows a not-found page with a link home for unknown routes
  - test: web/src/app/errors.test.tsx::shows an error state with retry when a page throws, and recovers
  - test: web/src/app/errors.test.tsx::clears the error state when navigating to another page
  - test: web/src/test/project-config.test.ts::bundles the Inter font locally and uses it as the UI font
  - test: web/src/test/project-config.test.ts::takes icons from the bundled lucide-react package, not an icon font or CDN
  - test: web/src/test/project-config.test.ts::runs the external-request check as part of the production build
  - test: web/src/app/brand-assets.test.ts::index.html links the bundled favicons and theme color from the brand head snippet
  - test: web/scripts/check-dist.test.ts::flags an external stylesheet or font in HTML
  - test: web/scripts/check-dist.test.ts::flags an inline script, an inline style block, and a style attribute
  - test: web/scripts/check-dist.test.ts::flags external url() and @import in CSS
  - test: web/scripts/check-dist.test.ts::flags an external URL in JS that is not on the allowlist
  - test: web/scripts/check-dist.test.ts::matches an allowlist entry without a trailing slash exactly, not as a prefix
  - test: web/src/app/a11y.test.tsx::has no serious or critical axe violations
  - test: web/src/app/a11y.test.tsx::offers a skip link first that moves focus to the main content
  - test: web/src/app/a11y.test.tsx::reaches every sidebar link with Tab and opens it with Enter
  - test: web/src/app/a11y.test.tsx::moves focus to the new page heading after navigation
  - test: web/src/app/a11y.test.tsx::draws a visible focus ring with the ring token on every focusable element
  - test: tests/devenv/smoke.sh::test_verify_passes_in_container
- Notes: Packages and licenses approved at start; TypeScript 6.0.3 and ESLint 9.39.5 instead of the newest majors because typescript-eslint and eslint-plugin-jsx-a11y do not support those yet. License exceptions in docs/adr/0004-license-exceptions.md. TanStack Query, zod, MSW, ECharts, and TanStack Table are deferred to the first feature that fetches or charts data. Contrast is tested from tokens because axe cannot evaluate color-contrast in jsdom; real-browser checks are not automated yet.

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

## F-005: Premium dark glass UI refinement (high priority)
- Status: done
- Phase: 0
- Acceptance:
  - [x] Dark theme uses the design brief palette: page #080824, sidebar #101038, surface #15153F, glass rgba(35, 38, 95, 0.35), secondary accent #6475FF, text #F5F7FF, secondary text #A8B0D0, borders rgba(130, 140, 255, 0.18); the accent stays brand teal #2EF5C8 and assets/brand is unchanged; the light theme gets the same token set with light values
  - [x] Every text and control color pair, including text on translucent glass composited over its backdrop, meets WCAG AA in both themes; status colors for success (teal), secondary series (indigo), warning (amber), and failure (coral) are defined per theme and meet 3:1 on card surfaces
  - [x] A shared GlassCard component (translucent background, thin border, one corner radius, teal edge highlights, hover elevation) frames the empty state, the page error state, and the not-found page
  - [x] The sidebar is translucent with a backdrop blur; the active item has a teal border, soft glow, and teal icon while inactive items stay muted; the main area has decorative teal and indigo ambient light that is hidden from assistive technology and never intercepts clicks
  - [x] Empty states show the area icon in a glowing ring with a title and description; the header connection selector and theme switch use the same glass styling
  - [x] Hover, focus, and theme transitions take 200 ms or less and are switched off under prefers-reduced-motion
  - [x] No behavior changes and no new dependencies: routes, navigation, theme logic, and all F-002 tests are unchanged and pass; the build URL check and the axe check pass in both themes
- Evidence:
  - test: web/src/app/theme-tokens.test.ts::dark theme palette
  - test: web/src/app/theme-tokens.test.ts::keeps brand teal as the accent color
  - test: web/src/app/theme-tokens.test.ts::defines every dark token for the light theme too
  - test: web/src/app/brand-assets.test.ts::is identical to assets/brand/
  - test: web/src/app/contrast.test.ts::meets 4.5:1
  - test: web/src/app/contrast.test.ts::meets 3:1
  - test: web/src/app/contrast.test.ts::composites translucent layers over the page before measuring
  - test: web/src/app/theme-tokens.test.ts::defines the status color %s in both themes
  - test: web/src/app/glass-ui.test.tsx::frame the empty state on every area page
  - test: web/src/app/glass-ui.test.tsx::frame the not-found page
  - test: web/src/app/glass-ui.test.tsx::frame the page error state
  - test: web/src/app/glass-ui.test.tsx::marks only the active item with the teal accent
  - test: web/src/app/glass-ui.test.tsx::is a translucent glass panel
  - test: web/src/app/glass-ui.test.tsx::is decorative: hidden from assistive technology and never clickable
  - test: web/src/app/glass-ui.test.tsx::show the area icon in a glowing ring
  - test: web/src/app/glass-ui.test.tsx::use the glass styling
  - test: web/src/app/theme-tokens.test.ts::keeps transitions at 200 ms or less
  - test: web/src/app/theme-tokens.test.ts::switches transitions and animations off under prefers-reduced-motion
  - test: web/src/app/theme-tokens.test.ts::adds no runtime dependency for the visual refinement
  - test: web/src/app/a11y.test.tsx::has no serious or critical axe violations
  - test: web/src/app/app-shell.test.tsx::has a sidebar link for every planned area, in order
  - test: web/src/components/theme-toggle.test.tsx::switches to Dark and persists the choice
  - test: web/src/test/project-config.test.ts::runs the external-request check as part of the production build
- Notes: From Ref/AdoPulse UI Modernization — Premium Dark Glass Design.txt and the Platform dashboard mock-up. Charts, KPI cards, and loading skeletons arrive with the features that show data; this feature defines their colors. A "next step" action in empty states waits for F-020, when Settings can add a connection. Visual sign-off: the user reviewed the dev server against the mock-up on 2026-11-14 ("now looks good"). F-002 test files are unchanged except contrast.test.ts, which was extended (translucent compositing, more pairs); every original pair is still checked.

# Phase 1: Mock Azure DevOps Server

## F-010: Mock ADO host and protocol conventions
- Status: done
- Phase: 1
- Acceptance:
  - [x] Routes are collection-scoped (`/{collection}/_apis/...` and `/{collection}/{project}/_apis/...`) like ADO Server; collections come from configuration and match case-insensitively; an unknown collection returns the ADO-style 404
  - [x] Every `_apis` request needs an api-version, as the `api-version` query parameter or in the `Accept` header; `7.0` is accepted; a missing or unsupported version returns 400 with the ADO-style error; unknown `_apis` routes return the ADO-style 404
  - [x] Error bodies contain `$id`, `innerException`, `message`, `typeName`, `typeKey`, `errorCode`, and `eventId`, never stack traces or exception details; every typeKey or message not confirmed by Microsoft docs is listed under Open questions in docs/MOCK-ADO.md
  - [x] List responses use the `{ "count", "value" }` envelope; a shared paging helper caps pages with `$top`, returns `x-ms-continuationtoken` only when more items exist, resumes from `continuationToken`, and rejects a malformed token with 400
  - [x] Requests without credentials or with a wrong PAT get 401 with a `WWW-Authenticate` header; Basic auth with the configured PAT succeeds whatever the username; the PAT comes only from configuration (no default in committed files), the mock refuses to start without one, and the comparison is constant-time
  - [x] Enums serialize as camelCase strings and dates as ISO 8601 UTC with a `Z` suffix, matching the 7.0 spec
  - [x] `GET {collection}/_apis/projects` returns an empty list envelope through the full pipeline, and an anonymous `GET /healthz` returns 200 for container health checks
- Evidence:
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/RoutingTests.cs::Collection_names_match_case_insensitively
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/RoutingTests.cs::Unknown_collection_returns_ado_404
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/RoutingTests.cs::Project_scoped_route_in_unknown_collection_returns_ado_404
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/RoutingTests.cs::Unknown_api_route_returns_ado_404
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/ApiVersionTests.cs::Api_version_in_the_query_string_is_accepted
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/ApiVersionTests.cs::Api_version_in_the_accept_header_is_accepted
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/ApiVersionTests.cs::Missing_api_version_returns_ado_400
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/ApiVersionTests.cs::Unsupported_api_version_returns_ado_400
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/ApiVersionTests.cs::Unsupported_api_version_in_the_accept_header_returns_ado_400
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/ErrorBodyTests.cs::Error_bodies_have_exactly_the_ado_fields
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/ErrorBodyTests.cs::Unexpected_exception_returns_ado_500_without_details
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/ErrorBodyTests.cs::Every_placeholder_type_key_is_listed_under_open_questions
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/PagingTests.cs::Top_caps_the_page_size
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/PagingTests.cs::Resumes_from_the_continuation_token_until_the_last_page
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/PagingTests.cs::Returns_no_token_when_everything_fits
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/PagingTests.cs::Rejects_a_malformed_continuation_token
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/ListResultTests.cs::Writes_the_envelope_and_continuation_header_when_more_items_exist
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/ListResultTests.cs::Follows_the_token_to_the_last_page_which_has_no_header
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/ListResultTests.cs::Invalid_paging_parameters_return_ado_400_over_http
  - test: tests/AdoPulse.MockAdo.Tests/Auth/AuthenticationTests.cs::Request_without_credentials_gets_401_with_www_authenticate
  - test: tests/AdoPulse.MockAdo.Tests/Auth/AuthenticationTests.cs::Wrong_pat_gets_401
  - test: tests/AdoPulse.MockAdo.Tests/Auth/AuthenticationTests.cs::Malformed_or_unsupported_authorization_gets_401
  - test: tests/AdoPulse.MockAdo.Tests/Auth/AuthenticationTests.cs::Configured_pat_succeeds_whatever_the_username
  - test: tests/AdoPulse.MockAdo.Tests/Auth/AuthenticationTests.cs::Mock_refuses_to_start_without_a_pat
  - test: tests/AdoPulse.MockAdo.Tests/Auth/AuthenticationTests.cs::Committed_configuration_contains_no_pat
  - test: tests/AdoPulse.MockAdo.Tests/Auth/PatValidatorTests.cs::Rejects_any_other_value
  - test: tests/AdoPulse.MockAdo.Tests/Auth/PatValidatorTests.cs::Compares_with_fixed_time_equality_over_hashes
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/JsonConventionTests.cs::Properties_and_enums_serialize_as_camel_case
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/JsonConventionTests.cs::Dates_serialize_as_iso_8601_utc_with_z
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/JsonConventionTests.cs::Fractional_seconds_are_kept_without_trailing_zeros
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/RoutingTests.cs::Projects_returns_an_empty_list_envelope
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/RoutingTests.cs::Health_endpoint_is_anonymous
- Notes: Test package Microsoft.AspNetCore.Mvc.Testing 10.0.15 (MIT). All error messages and typeKeys are placeholders (typeKeys start with "Placeholder") listed under Open questions in docs/MOCK-ADO.md, as is the check order. Constant-time PAT comparison is pinned by a source check, since timing cannot be measured reliably in a unit test. verify.sh now also allows anonymous endpoints in src/AdoPulse.MockAdo/Health/. .editorconfig gained a PascalCase rule for constants.

## F-011: Simulation engine core
- Status: done
- Phase: 1
- Acceptance:
  - [x] Simulated time comes only from an injected TimeProvider plus time advanced through the engine, in fixed steps, so state depends only on scenario, seed, start time, and elapsed simulated time: advancing one hour at once equals advancing 30 minutes twice, the same inputs give identical state, and a different seed gives a different world
  - [x] Scenario files default, large, and chaos ship with the mock and load through a validator; invalid scenarios fail with messages naming the field path (for example `collections[0].pools[1].agents`) for missing fields, negative counts, outcome rates not summing to 1, duplicate names, and unknown properties
  - [x] Loading a scenario builds the initial world from the seed: collections, projects, pools, and agents with names, versions, and creation times
  - [x] `POST /_mock/reset`, `POST /_mock/advance?seconds=N`, `POST /_mock/scenario`, and `GET /_mock/state` require the mock admin key header (configured, never committed, compared in constant time; a PAT is not enough); `seconds` must be a whole number from 1 to 604800; scenarios are chosen by name from the shipped list only, never by path
  - [x] Readers get an immutable snapshot swapped atomically after each step; a test with concurrent readers during ticks never observes a partially applied step
  - [x] In normal running the engine advances in real time on a background timer; in tests, time moves only when the test advances it
- Evidence:
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/DeterminismTests.cs::Same_scenario_seed_and_start_give_identical_state
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/DeterminismTests.cs::Advancing_one_hour_at_once_equals_advancing_30_minutes_twice
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/DeterminismTests.cs::Real_time_and_advanced_time_produce_the_same_state
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/DeterminismTests.cs::A_different_seed_gives_a_different_world
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/DeterminismTests.cs::State_advances_in_fixed_steps
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/DeterminismTests.cs::Random_sequence_is_fixed_for_a_seed
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/ScenarioValidationTests.cs::Shipped_scenarios_load
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/ScenarioValidationTests.cs::Catalog_lists_exactly_the_shipped_scenarios
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/ScenarioValidationTests.cs::Large_scenario_has_200_agents_and_50000_historical_builds
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/ScenarioValidationTests.cs::Chaos_scenario_turns_every_failure_on
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/ScenarioValidationTests.cs::Missing_field_is_reported_with_its_path
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/ScenarioValidationTests.cs::Negative_count_is_reported_with_its_path
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/ScenarioValidationTests.cs::Outcome_rates_must_sum_to_one
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/ScenarioValidationTests.cs::Duplicate_names_are_reported
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/ScenarioValidationTests.cs::Unknown_property_is_reported_with_its_path
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/ScenarioValidationTests.cs::Every_problem_is_reported_at_once
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/WorldGenerationTests.cs::Builds_collections_projects_pools_and_agents_from_the_scenario
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/WorldGenerationTests.cs::Agents_have_names_versions_and_creation_times
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/WorldGenerationTests.cs::Ids_are_unique_across_the_world
  - test: tests/AdoPulse.MockAdo.Tests/Control/ControlEndpointTests.cs::Control_endpoints_require_the_admin_key
  - test: tests/AdoPulse.MockAdo.Tests/Control/ControlEndpointTests.cs::A_pat_does_not_open_control_endpoints
  - test: tests/AdoPulse.MockAdo.Tests/Control/ControlEndpointTests.cs::The_admin_key_does_not_open_ado_routes
  - test: tests/AdoPulse.MockAdo.Tests/Control/ControlEndpointTests.cs::Advance_moves_simulated_time
  - test: tests/AdoPulse.MockAdo.Tests/Control/ControlEndpointTests.cs::Advance_rejects_seconds_outside_1_to_604800
  - test: tests/AdoPulse.MockAdo.Tests/Control/ControlEndpointTests.cs::Reset_restores_the_initial_world
  - test: tests/AdoPulse.MockAdo.Tests/Control/ControlEndpointTests.cs::Scenario_is_switched_by_name
  - test: tests/AdoPulse.MockAdo.Tests/Control/ControlEndpointTests.cs::Scenario_switch_rejects_paths_and_unknown_names
  - test: tests/AdoPulse.MockAdo.Tests/Control/ControlEndpointTests.cs::State_reports_the_world_summary
  - test: tests/AdoPulse.MockAdo.Tests/Control/ControlEndpointTests.cs::Mock_refuses_to_start_without_an_admin_key
  - test: tests/AdoPulse.MockAdo.Tests/Control/ControlEndpointTests.cs::Mock_refuses_to_start_when_the_admin_key_equals_the_pat
  - test: tests/AdoPulse.MockAdo.Tests/Control/ControlEndpointTests.cs::Admin_key_is_compared_in_constant_time
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/ScenarioValidationTests.cs::Catalog_never_resolves_paths_or_unknown_names
  - test: tests/AdoPulse.MockAdo.Tests/Auth/AuthenticationTests.cs::Committed_configuration_contains_no_pat
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/ConcurrencyTests.cs::Readers_never_see_a_partially_applied_step
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/ConcurrencyTests.cs::Concurrent_advances_are_serialized
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/TickerTests.cs::Ticker_advances_the_engine_with_real_time
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/TickerTests.cs::Ticker_stops_its_timer_on_shutdown
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/TickerTests.cs::Mock_host_runs_the_ticker_and_loads_the_configured_scenario
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/TickerTests.cs::Mock_host_time_moves_only_when_a_test_advances_it
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/DeterminismTests.cs::Time_does_not_move_unless_the_clock_or_an_advance_moves_it
- Notes: No new dependencies (tests use a hand-written ManualTimeProvider with manual timers). Randomness is a SplitMix64 generator in code, pinned by a test, so seeds stay stable across .NET versions. Scenarios are embedded and loaded by name only. Security review: no high or medium findings; the low finding "admin key may equal the PAT" was fixed with a startup check. Scenario format additions (stepSeconds, historicalBuilds, chaos.dropRate) are documented in docs/MOCK-ADO.md. Constant-time comparison is pinned by a source check, as in F-010.

## F-012: Mock projects, pools, and agents
- Status: done
- Phase: 1
- Acceptance:
  - [x] `GET {collection}/_apis/projects` returns TeamProjectReference items for the scenario's projects (id, name, url, state, revision, visibility, lastUpdateTime; description omitted when empty, as in the Learn sample) and honors $top, $skip, continuationToken, and stateFilter
  - [x] `GET {collection}/_apis/distributedtask/pools` returns TaskAgentPool items with size equal to the agent count and honors poolName and poolType
  - [x] `GET .../pools/{poolId}/agents` returns TaskAgent items; assignedRequest and lastCompletedRequest appear only when includeAssignedRequest or includeLastCompletedRequest is true; agentName filters by name; includeCapabilities adds systemCapabilities
  - [x] `GET .../pools/{poolId}/jobrequests` returns TaskAgentJobRequest items for the pool's queued, running, and recently finished jobs; the route is undocumented for 7.0 and listed under Open questions
  - [x] Simulation: jobs arrive at buildsPerHour over generated build definitions tied to pools, wait first-in first-out, go to an idle, enabled, online agent in their pool, run for a duration in the scenario's range, and finish with a result from the outcome rates; agents go offline and come back (agentOfflineChancePerHour) and get disabled and re-enabled (new agentDisableChancePerHour); a disabled agent finishes its current job but takes no new one; an agent going offline mid-job ends that job as abandoned
  - [x] The simulation stays deterministic (same seed, same jobs and agent states), and advancing the large scenario by a full week takes under 60 seconds in the dev container (carried over from the F-011 security review)
  - [x] An unknown pool id or project returns the ADO-style 404, and a non-numeric pool id is treated as unknown; every new error message is a listed placeholder
  - [x] Collections now come from the loaded scenario instead of MockAdo:Collections, so there is one source of truth
  - [x] Contract tests check property names, types, and enum values against fixtures derived from the Learn 7.0 definitions; every documented field the mock leaves out, and every value it has to choose (provisioningState, osDescription, URL formats, capability keys), is listed under Open questions
- Evidence:
  - test: tests/AdoPulse.MockAdo.Tests/Ado/ProjectsTests.cs::Returns_the_scenario_projects_as_team_project_references
  - test: tests/AdoPulse.MockAdo.Tests/Ado/ProjectsTests.cs::Top_skip_and_continuation_token_page_through_projects
  - test: tests/AdoPulse.MockAdo.Tests/Ado/ProjectsTests.cs::State_filter_selects_projects_by_state
  - test: tests/AdoPulse.MockAdo.Tests/Ado/ProjectsTests.cs::Invalid_parameters_return_ado_400
  - test: tests/AdoPulse.MockAdo.Tests/Ado/PoolsAndAgentsTests.cs::Pools_list_the_scenario_pools_with_their_size
  - test: tests/AdoPulse.MockAdo.Tests/Ado/PoolsAndAgentsTests.cs::Pools_honor_pool_name_and_type
  - test: tests/AdoPulse.MockAdo.Tests/Ado/PoolsAndAgentsTests.cs::Invalid_pool_type_returns_ado_400
  - test: tests/AdoPulse.MockAdo.Tests/Ado/PoolsAndAgentsTests.cs::Agents_list_the_pool_agents
  - test: tests/AdoPulse.MockAdo.Tests/Ado/PoolsAndAgentsTests.cs::Requests_appear_only_when_asked_for
  - test: tests/AdoPulse.MockAdo.Tests/Ado/PoolsAndAgentsTests.cs::Agent_name_filters_and_capabilities_are_optional
  - test: tests/AdoPulse.MockAdo.Tests/Ado/PoolsAndAgentsTests.cs::Job_requests_show_queued_running_and_finished_jobs
  - test: tests/AdoPulse.MockAdo.Tests/Ado/PoolsAndAgentsTests.cs::Agent_state_changes_show_through_the_api
  - test: tests/AdoPulse.MockAdo.Tests/Ado/PoolsAndAgentsTests.cs::Unknown_or_non_numeric_pool_returns_ado_404
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/AgentJobStepTests.cs::Generates_build_definitions_tied_to_pools
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/AgentJobStepTests.cs::Jobs_arrive_at_the_scenario_rate
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/AgentJobStepTests.cs::Queued_jobs_are_assigned_first_in_first_out
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/AgentJobStepTests.cs::Jobs_only_run_on_an_agent_of_their_own_pool_one_at_a_time
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/AgentJobStepTests.cs::Jobs_run_for_a_duration_in_the_scenario_range
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/AgentJobStepTests.cs::Results_follow_the_outcome_rates
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/AgentJobStepTests.cs::Agents_go_offline_and_come_back
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/AgentJobStepTests.cs::Agents_get_disabled_and_re_enabled
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/AgentJobStepTests.cs::A_disabled_agent_finishes_its_job_but_takes_no_new_one
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/AgentJobStepTests.cs::An_agent_going_offline_mid_job_abandons_it
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/AgentJobStepTests.cs::Finished_jobs_are_trimmed_to_the_most_recent_per_pool
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/AgentJobStepTests.cs::Same_seed_gives_the_same_jobs_and_agent_states
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/AgentJobStepTests.cs::Large_scenario_advances_a_full_week_within_60_seconds
  - test: tests/AdoPulse.MockAdo.Tests/Ado/ProjectsTests.cs::Unknown_project_in_a_project_route_returns_ado_404
  - test: tests/AdoPulse.MockAdo.Tests/Ado/ProjectsTests.cs::Projects_resolve_by_name_or_id_in_project_routes
  - test: tests/AdoPulse.MockAdo.Tests/Ado/ProjectsTests.cs::Collections_come_from_the_loaded_scenario
  - test: tests/AdoPulse.MockAdo.Tests/Protocol/ErrorBodyTests.cs::Every_placeholder_type_key_is_listed_under_open_questions
  - test: tests/AdoPulse.MockAdo.Tests/Ado/ContractTests.cs::Responses_match_the_learn_definitions
  - test: tests/AdoPulse.MockAdo.Tests/Ado/ContractTests.cs::Fields_the_mock_leaves_out_are_listed_as_open_questions
- Notes: Carried from the F-011 security review: add a timing test for the large scenario at the maximum /_mock/advance (one week, 120,960 steps under the engine lock) once agent and job steps exist, and lower the cap if it is too slow. Also confirm whether pools are server-level on ADO Server (open question in docs/MOCK-ADO.md). Decided at start: implement the undocumented pools/{poolId}/jobrequests route (option A), with no query parameters beyond api-version. Built: the 7.0 spec repository named in docs/MOCK-ADO.md no longer exists, so shapes come from Microsoft Learn, transcribed into tests/fixtures/ado-7.0 for contract tests. The large scenario advances a full week in about 3 s. F-010's empty-envelope test now filters on stateFilter=deleted, since projects are real; its intent is unchanged. No new dependencies.

## F-013: Mock builds, definitions, and timelines
- Status: done
- Phase: 1
- Acceptance:
  - [x] `GET {project}/_apis/build/definitions` and `GET {project}/_apis/build/builds` with statusFilter, resultFilter, minTime, maxTime, definitions, $top, and continuation
  - [x] `GET {project}/_apis/build/builds/{id}/timeline` returns Stage, Phase, Job, and Task records with correct parent links, state, and result
  - [x] Builds move through notStarted, inProgress, completed with succeeded, partiallySucceeded, failed, and canceled outcomes per scenario rates
  - [x] Nullable fields (startTime, finishTime, result) are null exactly when the real API would leave them empty
- Evidence:
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Definitions_list_the_project_definitions_with_their_queue
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Definitions_honor_ids_name_order_and_paging
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Status_and_result_filters_select_builds
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Status_values_the_simulation_never_produces_match_nothing
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Definitions_and_build_ids_filters_select_builds
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Min_and_max_time_filter_on_the_time_the_order_uses
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Min_time_is_inclusive_and_max_time_exclusive
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Builds_come_newest_queued_first_unless_query_order_says_otherwise
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Top_and_continuation_page_through_builds_without_repeats_while_builds_arrive
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Last_page_has_no_continuation_token
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::A_page_holds_at_most_the_default_page_size
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Get_returns_one_build
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Unknown_non_numeric_or_other_project_build_returns_ado_404
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Invalid_build_parameters_return_ado_400
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Invalid_definition_parameters_return_ado_400
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Build_queries_stay_fast_on_the_large_scenario
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Timeline_returns_linked_records_for_the_build
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildTimelineTests.cs::Timeline_has_stage_phase_job_and_task_records_linked_by_parent
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildTimelineTests.cs::Not_started_build_has_only_pending_records_without_times
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildTimelineTests.cs::Running_build_shows_finished_current_and_pending_tasks
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildTimelineTests.cs::Succeeded_build_completes_every_record_and_tasks_fill_the_run_time
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildTimelineTests.cs::Failed_or_canceled_build_stops_at_a_middle_task_and_skips_the_rest
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildTimelineTests.cs::Partially_succeeded_build_has_one_middle_task_with_a_warning
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildTimelineTests.cs::Abandoned_build_abandons_the_running_task_and_skips_the_rest
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildTimelineTests.cs::Running_view_matches_the_finished_timeline
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildTimelineTests.cs::Timeline_is_the_same_on_every_read
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildStepTests.cs::Builds_move_through_not_started_in_progress_and_completed
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildStepTests.cs::Every_finished_job_becomes_one_completed_build_with_the_same_values
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildStepTests.cs::Build_results_follow_the_outcome_rates
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildStepTests.cs::An_abandoned_job_fails_its_build
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildStepTests.cs::Historical_builds_finish_before_the_start_and_take_the_lowest_ids
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildStepTests.cs::Historical_results_follow_the_outcome_rates
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildStepTests.cs::History_does_not_change_the_live_simulation
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildStepTests.cs::Same_seed_gives_the_same_builds_and_timelines
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/BuildStepTests.cs::Large_scenario_with_builds_loads_and_advances_a_full_week_within_60_seconds
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Builds_match_the_simulated_builds_and_their_job_requests
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildsTests.cs::Nullable_fields_are_omitted_until_the_build_reaches_them
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildContractTests.cs::Build_responses_match_the_learn_definitions
  - test: tests/AdoPulse.MockAdo.Tests/Ado/BuildContractTests.cs::Build_fields_the_mock_leaves_out_are_listed_as_open_questions
- Notes: Built per Learn 7.0 (Builds - List and Get, Timeline - Get, Definitions - List; server and services views are identical), transcribed into tests/fixtures/ado-7.0 (ContractChecker now checks typed arrays such as `Issue[]`). Each build is the build-side view of its one agent job (same id, number, definition, project, plan, queue/assign/finish times); an abandoned job fails its build. Nullable fields are omitted, not written as null, following the mock convention. Spec-silent choices (default queueTimeDescending order, 1,000 default page size, minTime inclusive and maxTime exclusive on the order's time, keyset continuation token, timeline shape and skipped tasks, URL/URI formats, queue = pool) are listed under Open questions in docs/MOCK-ADO.md. History is generated from its own random sequence, so it never changes the live simulation. Mutation check: 10 mutations of BuildStep, BuildMapper, BuildQuery (order, order time, keyset, maxTime boundary), BuildTimeline, BuildHistoryGenerator, and BuildState were all killed; the maxTime boundary mutation survived at first and Min_time_is_inclusive_and_max_time_exclusive was added. No new dependencies.

## F-014: Mock work items, WIQL, and attachments
- Status: done
- Phase: 1
- Acceptance:
  - [x] `POST {project}/_apis/wit/wiql` supports the documented subset in docs/MOCK-ADO.md and rejects anything else with a clear error
  - [x] `GET _apis/wit/workitems?ids=` enforces the 200 ID limit like the real API
  - [x] Work item updates include AttachedFile relation additions with resourceCreatedDate
  - [x] Seed data covers Bug, Task, User Story, Feature, Epic, Test Case with realistic state distributions
- Evidence:
  - test: tests/AdoPulse.MockAdo.Tests/Wiql/WiqlParserTests.cs::Parses_the_documented_subset
  - test: tests/AdoPulse.MockAdo.Tests/Wiql/WiqlParserTests.cs::Rejects_anything_outside_the_subset_with_a_clear_message
  - test: tests/AdoPulse.MockAdo.Tests/Wiql/WiqlParserTests.cs::Errors_name_the_position_of_the_problem
  - test: tests/AdoPulse.MockAdo.Tests/Wiql/WiqlParserTests.cs::Rejects_queries_longer_than_32000_characters
  - test: tests/AdoPulse.MockAdo.Tests/Wiql/WiqlParserTests.cs::Random_garbage_never_throws
  - test: tests/AdoPulse.MockAdo.Tests/Wiql/WiqlEvaluatorTests.cs::Conditions_filter_with_each_operator
  - test: tests/AdoPulse.MockAdo.Tests/Wiql/WiqlEvaluatorTests.cs::Without_time_precision_dates_compare_by_utc_day
  - test: tests/AdoPulse.MockAdo.Tests/Wiql/WiqlEvaluatorTests.cs::With_time_precision_dates_compare_exactly
  - test: tests/AdoPulse.MockAdo.Tests/Wiql/WiqlEvaluatorTests.cs::Today_is_midnight_utc_of_the_simulated_day
  - test: tests/AdoPulse.MockAdo.Tests/Wiql/WiqlEvaluatorTests.cs::Order_by_sorts_by_each_field_then_by_id
  - test: tests/AdoPulse.MockAdo.Tests/Ado/WiqlTests.cs::Wiql_returns_references_to_the_matching_work_items
  - test: tests/AdoPulse.MockAdo.Tests/Ado/WiqlTests.cs::Queries_outside_the_subset_return_an_ado_400_that_says_why
  - test: tests/AdoPulse.MockAdo.Tests/Ado/WiqlTests.cs::Malformed_bodies_return_an_ado_400
  - test: tests/AdoPulse.MockAdo.Tests/Ado/WiqlTests.cs::Requests_need_a_pat_and_an_api_version
  - test: tests/AdoPulse.MockAdo.Tests/Ado/WiqlTests.cs::Over_20000_results_return_the_ado_error_and_created_date_ranges_split_the_query
  - test: tests/AdoPulse.MockAdo.Tests/Ado/WiqlTests.cs::Exactly_20000_results_are_allowed
  - test: tests/AdoPulse.MockAdo.Tests/Ado/WiqlTests.cs::Changed_date_queries_find_what_the_running_simulation_changed
  - test: tests/AdoPulse.MockAdo.Tests/Ado/WiqlTests.cs::Counts_by_type_and_state_through_wiql_and_batched_reads_match_the_simulation
  - test: tests/AdoPulse.MockAdo.Tests/Ado/WorkItemsTests.cs::The_list_returns_up_to_200_ids_and_refuses_more
  - test: tests/AdoPulse.MockAdo.Tests/Ado/WorkItemsTests.cs::Requested_fields_are_returned_in_the_requested_id_order
  - test: tests/AdoPulse.MockAdo.Tests/Ado/WorkItemsTests.cs::Invalid_list_parameters_return_an_ado_400
  - test: tests/AdoPulse.MockAdo.Tests/Ado/WorkItemsTests.cs::Unknown_ids_fail_the_request_unless_the_error_policy_omits_them
  - test: tests/AdoPulse.MockAdo.Tests/Ado/WorkItemsTests.cs::Updates_have_one_entry_per_revision_with_attached_file_additions
  - test: tests/AdoPulse.MockAdo.Tests/Ado/WorkItemsTests.cs::Attachments_added_by_the_running_simulation_show_up_in_updates
  - test: tests/AdoPulse.MockAdo.Tests/Ado/WorkItemsTests.cs::Attachments_appear_as_attached_file_relations_only_when_relations_are_expanded
  - test: tests/AdoPulse.MockAdo.Tests/Ado/WorkItemContractTests.cs::Responses_match_the_learn_definitions
  - test: tests/AdoPulse.MockAdo.Tests/Ado/WorkItemContractTests.cs::Fields_the_mock_leaves_out_are_listed_as_open_questions
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/WorkItemSimulationTests.cs::Seed_data_covers_the_six_types_with_realistic_state_distributions
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/WorkItemSimulationTests.cs::Seeded_states_are_agile_process_states_of_each_type
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/WorkItemSimulationTests.cs::Seeded_history_leads_to_each_state_in_workflow_order
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/WorkItemSimulationTests.cs::The_first_project_holds_the_most_work_items
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/WorkItemSimulationTests.cs::Work_items_are_created_changed_and_given_attachments_over_time
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/WorkItemSimulationTests.cs::Same_seed_gives_the_same_work_items_and_other_sequences_do_not_shift
  - test: tests/AdoPulse.MockAdo.Tests/Simulation/WorkItemSimulationTests.cs::Large_scenario_work_items_load_and_advance_a_full_week_quickly
- Notes: Shapes from Learn 7.0 (Query By Wiql, Work Items - List, Updates - List), transcribed into tests/fixtures/ado-7.0; states from Learn's Agile workflow pages. Spec choices, each listed under Open questions in docs/MOCK-ADO.md: over 20,000 WIQL results is a placeholder 400 (Learn says Services truncates silently; Server behavior undocumented); without timePrecision dates compare by UTC day and a literal with a time is refused; @today is midnight UTC of simulated time; string comparisons ignore case; errorPolicy=omit leaves unknown items out; fields with $expand is accepted. The subset in docs/MOCK-ADO.md was widened slightly (System.Id in WHERE, System.Title in SELECT/ORDER BY, several SELECT and ORDER BY fields, optional WHERE, collection-scope WIQL). Task's Active state has no text source on Learn (diagram only). large.json now has 70,000 work items and projects are weighted 1, 1/2, 1/3, ... so Platform (about 24,000) needs a split query. Work items use their own seeded random streams, so they do not shift agent, job, or build sequences. Tests were written right after the code rather than first; a mutation check compensated: 9 mutants (operator, day precision, @today offset, 200-id limit, 20,000 limit, relation additions, state step, WHERE field check, seeded attachment rate), all killed. Work items add about 3 s to loading and a one-week advance of the large scenario. Security review: no high or medium findings; low: a 32,000-character IN list over 70,000 items costs some CPU per request (mock only, behind the PAT). No new dependencies.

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
- Status: done
- Phase: 2
- Acceptance:
  - [x] Profile model and table: name (unique, 1-100 characters), kind (Server or Services), base URL, collections (1-50 valid ADO collection names), api-version (7.0; 7.1 waits for F-062), auth mode (Integrated or Pat; Entra waits for F-062), optional trusted CA bundle path, and capabilities (filled by the F-021 probe), with optimistic concurrency; added by a new SQLite migration
  - [x] Validation returns ProblemDetails errors per field: an absolute http(s) URL with a host and no credentials, query, or fragment; https required except in the Development environment for loopback hosts; Pat mode requires a secret and Integrated forbids one; duplicate names rejected
  - [x] Secrets are encrypted with ASP.NET Data Protection (application name AdoPulse; keys in DataProtection:KeysPath, protected with a configured certificate; outside Development on non-Windows platforms, unprotected keys fail startup; DPAPI on Windows is verified in F-064); responses carry hasSecret only; omitting the secret on update keeps it, and clearSecret removes it; a log-capture test proves no secret appears in logs, responses, or audit entries
  - [x] `/api/admin/connections` CRUD (Admin, antiforgery header on changes, 409 on a stale version, request bodies capped at 64 KB with 413 beyond; anonymous requests get 401) and `GET /api/connections` (Viewer: id and name for the selector); every create, update, delete, and secret change writes an audit entry (who, what, when, client IP) that the app can append but never change or delete
  - [x] Profiles can be seeded from configuration (Connections:Seed) at startup: a profile is created only when its name is new and is never overwritten; seeded secrets come only from configuration such as environment variables
  - [x] Settings page (Admin) lists profiles and supports add, edit, and delete with inline validation errors from the API, a write-only secret field ("leave blank to keep"), and a delete confirmation; non-Admins see a read-only notice; loading, empty, error, and data states each have a test
  - [x] The header connection selector lists profiles from the API, remembers the choice through preferences.ts, and has loading, empty ("No connections configured", with a Settings link for Admins), and error states; it stays keyboard-usable and axe-clean
  - [x] One documented command runs the mock, the API (DevelopmentLocal), and the web dev server with an /api proxy, so the Settings page can add a connection to the mock in a browser
- Evidence:
  - test: tests/AdoPulse.Data.Tests/ConnectionStorageTests.cs::Profiles_round_trip_with_their_collections_and_capabilities
  - test: tests/AdoPulse.Data.Tests/ConnectionStorageTests.cs::Names_are_unique_regardless_of_case
  - test: tests/AdoPulse.Data.Tests/ConnectionStorageTests.cs::A_stale_version_is_detected_on_save
  - test: tests/AdoPulse.Data.Tests/MigrationTests.cs::Sqlite_migrations_match_the_model
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionValidatorTests.cs::A_valid_profile_passes
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionValidatorTests.cs::Base_url_must_be_an_absolute_https_url_without_credentials_query_or_fragment
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionValidatorTests.cs::Http_is_allowed_only_for_loopback_hosts_in_development
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionValidatorTests.cs::Each_field_is_checked_and_reported_by_name
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionValidatorTests.cs::Name_longer_than_100_characters_is_rejected
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionValidatorTests.cs::Collections_must_be_one_to_fifty_valid_unique_names
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionValidatorTests.cs::More_than_fifty_collections_are_rejected
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionValidatorTests.cs::Pat_mode_needs_a_secret_unless_one_is_already_stored
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionValidatorTests.cs::Integrated_mode_forbids_a_secret
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionValidatorTests.cs::Error_messages_never_echo_the_secret
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionEndpointTests.cs::Validation_errors_come_back_per_field
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionEndpointTests.cs::Duplicate_names_are_rejected_as_a_field_error
  - test: tests/AdoPulse.Api.Tests/Connections/SecretProtectionTests.cs::Secrets_are_stored_encrypted_and_never_returned
  - test: tests/AdoPulse.Api.Tests/Connections/SecretProtectionTests.cs::Omitting_the_secret_keeps_it_and_clear_secret_removes_it
  - test: tests/AdoPulse.Api.Tests/Connections/SecretProtectionTests.cs::Secrets_never_reach_logs_responses_or_the_audit_log
  - test: tests/AdoPulse.Api.Tests/Connections/SecretProtectionTests.cs::Keys_are_persisted_encrypted_at_rest
  - test: tests/AdoPulse.Api.Tests/Connections/SecretProtectionTests.cs::Startup_refuses_unprotected_keys_outside_development
  - test: tests/AdoPulse.Api.Tests/Connections/SecretProtectionTests.cs::Development_allows_unprotected_keys
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionEndpointTests.cs::Admins_create_read_update_and_delete_profiles
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionEndpointTests.cs::Viewers_list_names_for_the_selector_but_cannot_manage
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionEndpointTests.cs::Changes_without_the_antiforgery_header_are_rejected
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionEndpointTests.cs::A_stale_version_gets_409_and_changes_nothing
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionEndpointTests.cs::Unknown_profiles_get_404
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionEndpointTests.cs::Every_change_is_audited_with_who_what_when_and_where
  - test: tests/AdoPulse.Data.Tests/ConnectionStorageTests.cs::Audit_entries_can_be_added_but_never_changed_or_deleted
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionEndpointTests.cs::Anonymous_requests_get_401_and_change_nothing
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionEndpointTests.cs::Oversized_bodies_get_413_and_change_nothing
  - test: tests/AdoPulse.Api.Tests/Security/HealthAndEndpointTests.cs::Every_endpoint_has_an_explicit_policy_and_only_health_probes_and_sign_in_are_anonymous
  - test: tests/AdoPulse.Api.Tests/Security/HealthAndEndpointTests.cs::Every_state_changing_endpoint_requires_the_antiforgery_header
  - test: tests/AdoPulse.Api.Tests/Connections/SeedingTests.cs::Seeds_a_new_profile_with_its_secret_from_configuration
  - test: tests/AdoPulse.Api.Tests/Connections/SeedingTests.cs::Never_overwrites_an_existing_profile
  - test: tests/AdoPulse.Api.Tests/Connections/SeedingTests.cs::An_invalid_seed_stops_startup_with_the_field_errors
  - test: web/src/features/settings/settings-page.test.tsx::shows a loading state
  - test: web/src/features/settings/settings-page.test.tsx::shows an empty state with a way to add the first connection
  - test: web/src/features/settings/settings-page.test.tsx::shows an error state with a retry that recovers
  - test: web/src/features/settings/settings-page.test.tsx::lists connections without ever showing a secret
  - test: web/src/features/settings/settings-page.test.tsx::tells non-Admins they cannot manage connections
  - test: web/src/features/settings/settings-page.test.tsx::adds a connection and shows field errors from the API inline
  - test: web/src/features/settings/settings-page.test.tsx::keeps the saved token when the token field is left blank on edit
  - test: web/src/features/settings/settings-page.test.tsx::explains a conflict when someone else changed the connection
  - test: web/src/features/settings/settings-page.test.tsx::asks for confirmation before deleting, then deletes with the loaded version
  - test: web/src/features/settings/settings-page.test.tsx::keeps the form accessible
  - test: web/src/lib/api-client.test.ts::sends the antiforgery header on changes but not on reads
  - test: web/src/lib/api-client.test.ts::turns a validation problem into field errors
  - test: web/src/lib/api-client.test.ts::rejects a response that does not match its schema
  - test: web/src/lib/api-client.test.ts::handles a server error without a problem body
  - test: web/src/components/connection-selector.test.tsx::shows a loading state while connections load
  - test: web/src/components/connection-selector.test.tsx::says no connections are configured and links Admins to Settings
  - test: web/src/components/connection-selector.test.tsx::shows no Settings link to non-Admins
  - test: web/src/components/connection-selector.test.tsx::shows an error state when connections cannot load
  - test: web/src/components/connection-selector.test.tsx::lists connections and remembers the choice
  - test: web/src/components/connection-selector.test.tsx::restores the remembered connection on the next visit
  - test: web/src/components/connection-selector.test.tsx::falls back to the first connection when the remembered one is gone
  - test: web/src/components/connection-selector.test.tsx::is reachable with Tab and named, so the keyboard can change it
  - test: web/src/components/connection-selector.test.tsx::has no serious or critical axe violations with connections listed
  - test: web/src/app/a11y.test.tsx::has no serious or critical axe violations
  - test: tests/devenv/dev-stack-check.sh::test_web_app_is_served
  - test: tests/devenv/dev-stack-check.sh::test_api_answers_through_the_proxy_as_the_dev_user
  - test: tests/devenv/dev-stack-check.sh::test_a_connection_to_the_mock_can_be_added_and_listed
  - test: tests/devenv/dev-stack-check.sh::test_the_mock_accepts_the_printed_token
- Changed criteria (user decision, 2026-11-15): "keys protected with DPAPI on Windows" moved to F-064, because the gate runs on Linux and nothing in the repo runs .NET on Windows; the Windows branch of DataProtectionRegistration is written but unverified until then. The security review's low findings 1 and 2 were fixed in this feature and added to the endpoints criterion: a 401 test per connection endpoint, and a 64 KB body limit proven on real Kestrel (the in-memory TestServer does not enforce body limits).
- Notes: tests/devenv/dev-stack-check.sh runs in the dev container (`docker compose -f compose.dev.yaml run --rm -T dev bash tests/devenv/dev-stack-check.sh`), not in verify.sh; it passed twice in a row on 2026-11-15. Startup-failure tests for the API and the mock now start the real host (StartupProbe through ApiHost/MockHost) instead of WebApplicationFactory, whose deferred host intermittently reported ObjectDisposedException instead of the startup error; the mock's Program.cs moved into MockHost.cs unchanged in behavior, and its three single-purpose factories were removed. Collection names use a conservative character rule (open question in docs/MOCK-ADO.md). Deleting a profile has no foreign key to collected data; history stays until retention removes it. Dependencies: @tanstack/react-query 5.107.1 (MIT), zod 4.6.7 (MIT), msw 3.0.6 (MIT, dev only).

## F-021: Typed ADO client with resilience and capability probe
- Status: done
- Phase: 2
- Acceptance:
  - [x] Connection auth modes `Pat`, `WindowsCredentials` (new: a username as `DOMAIN\user` or `user@domain` plus a password, kept encrypted and write-only like a PAT), and `Integrated` (the app's own Windows identity); a new migration adds the username; per-field validation; username changes are audited; the Settings form offers "Use a Windows username and password" with Username and Password (blank keeps the saved one), and the card shows "Windows account DOMAIN\user"
  - [x] On the wire: a PAT is sent as Basic with an empty username; `WindowsCredentials` and `Integrated` use Negotiate (Kerberos, NTLM fallback) only, never Basic; credentials are bound to the profile's base URL and are never sent to another host
  - [x] One typed client per profile in AdoPulse.AzureDevOps: a handler refuses any request whose scheme, host, or port differs from the profile's base URL before it is sent; redirects are not followed; 30-second timeout per request and a 16 MB response cap (both configurable); TLS validation always on, and the profile's PEM CA bundle is trusted for that profile only, in `Http/TlsValidation.cs`; a missing or invalid bundle gives a specific error; tested against a real HTTPS endpoint with a test CA
  - [x] Resilience, hand-written (no new packages): GETs are retried on network errors, timeouts, 429, 502, 503, and 504, up to 3 attempts with exponential backoff and jitter; Retry-After is honored up to 60 seconds and a longer wait fails as rate limited; 400, 401, 403, and 404 are never retried; a circuit breaker per profile opens after 5 consecutive failures and fails fast for 30 seconds; timing uses TimeProvider and is tested deterministically
  - [x] Paging through an async enumerable that follows `x-ms-continuationtoken`, stops when no token is returned, refuses a repeated token, stops at a maximum page count, and honors cancellation; tested against the mock with a small `$top`
  - [x] Client DTOs for projects, pools, agents, and job requests written from the 7.0 spec, separate from the mock's; unknown fields are ignored, missing or null optional fields become null, and unknown enum values are kept as strings; chaos fixtures (extra fields, nulls, unknown enum values, empty lists) in tests/fixtures; contract tests against the running mock
  - [x] Typed client errors (auth failed, not found, rate limited, unavailable, TLS failed, timeout, host not allowed, response too large) whose messages never contain secrets, headers, or raw response bodies; a log-capture test proves a PAT and a password never appear in logs, including HttpClient logging, or in errors
  - [x] Capability probe: one cheap endpoint per area, core (projects) and distributed task (pools) for now (later features add theirs with the matching mock routes); records per area available, not permitted, or not available, plus the probe time and a sanitized summary on the profile; runs when an Admin presses Test connection (`POST /api/admin/connections/{id}/test`: Admin, antiforgery header, rate-limited) and after each save; the daily refresh comes with F-023
  - [x] Settings: a Test connection button with loading, success (capabilities listed), and error states (for example "Sign-in to Azure DevOps failed"); the card shows the last test time and the capabilities; each state has a test. Hiding unavailable areas is done by each area's own feature (F-030 onward), since no area page shows data yet
- Evidence:
  - test: tests/AdoPulse.Data.Tests/ConnectionStorageTests.cs::The_windows_username_and_the_probe_result_round_trip
  - test: tests/AdoPulse.Data.Tests/ConnectionStorageTests.cs::A_profile_saved_before_the_probe_existed_loads_with_no_probe_areas
  - test: tests/AdoPulse.Data.Tests/MigrationTests.cs::Sqlite_migrations_match_the_model
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionValidatorTests.cs::Windows_credentials_with_a_domain_account_and_a_password_pass
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionValidatorTests.cs::Windows_credentials_need_a_DOMAIN_user_or_user_at_domain_username
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionValidatorTests.cs::Windows_usernames_longer_than_256_characters_are_rejected
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionValidatorTests.cs::Windows_credentials_need_a_password_unless_one_is_already_stored
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionValidatorTests.cs::Only_windows_credentials_take_a_username
  - test: tests/AdoPulse.Api.Tests/Connections/WindowsCredentialsTests.cs::A_windows_account_is_saved_with_its_password_encrypted_and_never_returned
  - test: tests/AdoPulse.Api.Tests/Connections/WindowsCredentialsTests.cs::Changing_between_secret_modes_needs_a_new_secret
  - test: tests/AdoPulse.Api.Tests/Connections/WindowsCredentialsTests.cs::Leaving_the_password_blank_on_edit_keeps_it
  - test: tests/AdoPulse.Api.Tests/Connections/WindowsCredentialsTests.cs::Switching_to_integrated_removes_the_account_and_its_password
  - test: tests/AdoPulse.Api.Tests/Connections/WindowsCredentialsTests.cs::A_username_change_is_audited_without_the_password
  - test: tests/AdoPulse.Api.Tests/Connections/SeedingTests.cs::Seeds_a_windows_account_with_its_username
  - test: tests/AdoPulse.AzureDevOps.Tests/TransportTests.cs::A_pat_is_sent_as_basic_with_an_empty_username
  - test: tests/AdoPulse.AzureDevOps.Tests/TransportTests.cs::Windows_credentials_are_offered_only_for_negotiate_and_ntlm_on_the_base_url
  - test: tests/AdoPulse.AzureDevOps.Tests/TransportTests.cs::Integrated_offers_the_apps_own_identity_only_for_negotiate_and_ntlm_on_the_base_url
  - test: tests/AdoPulse.AzureDevOps.Tests/TransportTests.cs::A_pat_connection_offers_no_windows_credentials_and_nothing_follows_redirects
  - test: tests/AdoPulse.AzureDevOps.Tests/TransportTests.cs::A_windows_password_is_never_sent_to_a_server_that_asks_for_basic
  - test: tests/AdoPulse.AzureDevOps.Tests/TransportTests.cs::Redirects_are_not_followed_and_the_target_never_hears_from_the_client
  - test: tests/AdoPulse.AzureDevOps.Tests/LimitsTests.cs::Requests_to_any_other_scheme_host_or_port_are_refused_before_sending
  - test: tests/AdoPulse.AzureDevOps.Tests/LimitsTests.cs::The_host_check_ignores_case
  - test: tests/AdoPulse.AzureDevOps.Tests/LimitsTests.cs::Every_request_carries_the_api_version
  - test: tests/AdoPulse.AzureDevOps.Tests/LimitsTests.cs::A_request_that_takes_too_long_times_out
  - test: tests/AdoPulse.AzureDevOps.Tests/LimitsTests.cs::A_response_announced_as_too_large_is_refused_without_reading_it
  - test: tests/AdoPulse.AzureDevOps.Tests/LimitsTests.cs::A_response_that_grows_past_the_cap_while_streaming_is_refused
  - test: tests/AdoPulse.AzureDevOps.Tests/TlsTests.cs::A_server_signed_by_an_unknown_ca_is_refused
  - test: tests/AdoPulse.AzureDevOps.Tests/TlsTests.cs::The_profiles_ca_bundle_makes_its_internal_ca_trusted
  - test: tests/AdoPulse.AzureDevOps.Tests/TlsTests.cs::A_trusted_ca_does_not_excuse_a_certificate_for_another_host_name
  - test: tests/AdoPulse.AzureDevOps.Tests/TlsTests.cs::A_missing_bundle_gives_a_specific_error
  - test: tests/AdoPulse.AzureDevOps.Tests/TlsTests.cs::A_bundle_without_certificates_gives_a_specific_error
  - test: tests/AdoPulse.AzureDevOps.Tests/ResilienceTests.cs::Transient_statuses_are_retried_until_one_succeeds
  - test: tests/AdoPulse.AzureDevOps.Tests/ResilienceTests.cs::Network_errors_are_retried
  - test: tests/AdoPulse.AzureDevOps.Tests/ResilienceTests.cs::After_three_attempts_the_last_failure_is_reported
  - test: tests/AdoPulse.AzureDevOps.Tests/ResilienceTests.cs::Client_errors_are_never_retried
  - test: tests/AdoPulse.AzureDevOps.Tests/ResilienceTests.cs::Backoff_doubles_with_jitter_inside_its_bounds
  - test: tests/AdoPulse.AzureDevOps.Tests/ResilienceTests.cs::Retry_after_is_honored
  - test: tests/AdoPulse.AzureDevOps.Tests/ResilienceTests.cs::A_retry_after_longer_than_60_seconds_fails_at_once_as_rate_limited
  - test: tests/AdoPulse.AzureDevOps.Tests/ResilienceTests.cs::The_circuit_opens_after_five_failed_requests_and_fails_fast
  - test: tests/AdoPulse.AzureDevOps.Tests/ResilienceTests.cs::The_circuit_lets_a_request_through_after_30_seconds_and_closes_on_success
  - test: tests/AdoPulse.AzureDevOps.Tests/ResilienceTests.cs::Answers_like_401_and_404_do_not_count_toward_the_circuit
  - test: tests/AdoPulse.AzureDevOps.Tests/PagingTests.cs::Every_project_arrives_exactly_once_across_pages_from_the_mock
  - test: tests/AdoPulse.AzureDevOps.Tests/PagingTests.cs::Paging_stops_when_no_token_comes_back
  - test: tests/AdoPulse.AzureDevOps.Tests/PagingTests.cs::The_token_is_passed_on_the_next_request
  - test: tests/AdoPulse.AzureDevOps.Tests/PagingTests.cs::A_repeated_token_stops_paging_with_an_error
  - test: tests/AdoPulse.AzureDevOps.Tests/PagingTests.cs::Paging_stops_at_the_page_limit
  - test: tests/AdoPulse.AzureDevOps.Tests/PagingTests.cs::Cancellation_stops_paging
  - test: tests/AdoPulse.AzureDevOps.Tests/ParsingTests.cs::Projects_with_unknown_fields_nulls_and_unknown_enum_values_are_read
  - test: tests/AdoPulse.AzureDevOps.Tests/ParsingTests.cs::Pools_keep_unknown_types_as_text_and_nulls_as_null
  - test: tests/AdoPulse.AzureDevOps.Tests/ParsingTests.cs::Agents_with_nested_requests_missing_fields_and_odd_capabilities_are_read
  - test: tests/AdoPulse.AzureDevOps.Tests/ParsingTests.cs::Empty_or_missing_lists_read_as_empty
  - test: tests/AdoPulse.AzureDevOps.Tests/ParsingTests.cs::A_body_that_is_not_json_is_an_invalid_response
  - test: tests/AdoPulse.AzureDevOps.Tests/ContractTests.cs::Projects_are_read_with_their_fields
  - test: tests/AdoPulse.AzureDevOps.Tests/ContractTests.cs::Pools_agents_and_job_requests_are_read_with_their_fields
  - test: tests/AdoPulse.AzureDevOps.Tests/ContractTests.cs::A_wrong_pat_is_an_auth_failure
  - test: tests/AdoPulse.AzureDevOps.Tests/ContractTests.cs::An_unknown_collection_is_not_found
  - test: tests/AdoPulse.AzureDevOps.Tests/ErrorTests.cs::Each_status_maps_to_a_kind_and_the_text_holds_no_secret_or_body
  - test: tests/AdoPulse.AzureDevOps.Tests/ErrorTests.cs::A_connection_never_prints_its_secret
  - test: tests/AdoPulse.AzureDevOps.Tests/ErrorTests.cs::A_network_failure_is_unavailable_without_the_inner_details
  - test: tests/AdoPulse.AzureDevOps.Tests/ProbeTests.cs::Against_the_mock_every_area_is_available
  - test: tests/AdoPulse.AzureDevOps.Tests/ProbeTests.cs::A_wrong_pat_fails_the_probe_with_a_sign_in_message
  - test: tests/AdoPulse.AzureDevOps.Tests/ProbeTests.cs::An_unknown_collection_fails_the_probe_and_names_it
  - test: tests/AdoPulse.AzureDevOps.Tests/ProbeTests.cs::A_forbidden_area_is_not_permitted_and_a_missing_one_not_available
  - test: tests/AdoPulse.AzureDevOps.Tests/ProbeTests.cs::An_area_counts_as_available_only_when_every_collection_has_it
  - test: tests/AdoPulse.AzureDevOps.Tests/ProbeTests.cs::An_unreachable_server_fails_the_probe_with_the_kind_of_failure
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionTestTests.cs::Testing_runs_the_probe_with_the_saved_pat_and_saves_the_result
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionTestTests.cs::The_profile_shows_the_last_test
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionTestTests.cs::A_refused_sign_in_is_reported_and_saved
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionTestTests.cs::A_windows_account_is_handed_to_the_client_with_its_password
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionTestTests.cs::Secrets_never_reach_logs_or_responses_while_testing
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionTestTests.cs::Only_admins_with_the_antiforgery_header_may_test
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionTestTests.cs::An_unknown_profile_gets_404
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionTestTests.cs::Testing_is_rate_limited_per_user
  - test: tests/AdoPulse.Api.Tests/Connections/ConnectionTestTests.cs::A_secret_that_can_no_longer_be_decrypted_is_reported_without_calling_azure_devops
  - test: tests/AdoPulse.Api.Tests/Security/HealthAndEndpointTests.cs::Every_endpoint_has_an_explicit_policy_and_only_health_probes_and_sign_in_are_anonymous
  - test: tests/AdoPulse.Api.Tests/Security/HealthAndEndpointTests.cs::Every_state_changing_endpoint_requires_the_antiforgery_header
  - test: web/src/features/settings/settings-page.test.tsx::adds a connection that signs in with a Windows username and password
  - test: web/src/features/settings/settings-page.test.tsx::shows the Windows account on the connection, never the password
  - test: web/src/features/settings/settings-page.test.tsx::asks for a new secret when the sign-in method changes
  - test: web/src/features/settings/settings-page.test.tsx::tests a connection and lists what it can read
  - test: web/src/features/settings/settings-page.test.tsx::says why a test failed
  - test: web/src/features/settings/settings-page.test.tsx::shows an error when the test cannot run
  - test: web/src/features/settings/settings-page.test.tsx::disables the test button while testing
  - test: web/src/features/settings/settings-page.test.tsx::says a connection has not been tested yet
  - test: web/src/features/settings/settings-page.test.tsx::tests a connection right after it is saved
  - test: web/src/features/settings/settings-page.test.tsx::keeps the form accessible
  - test: tests/devenv/dev-stack-check.sh::test_test_connection_reaches_the_mock
- Notes: Criteria refined and approved 2026-11-15. User sign-in to AdoPulse stays Windows (Negotiate, F-025); connections to Azure DevOps Server use a PAT or a Windows username and password, with Integrated kept as the credential-free option. The mock speaks only Basic (PAT), so a real Kerberos or NTLM handshake cannot be tested here: tests prove where and how credentials are offered, and the handshake is listed in docs/MOCK-ADO.md for the first run inside the real network. On Linux hosts NTLM needs the gss-ntlmssp package (documented). Resilience is hand-written to avoid importing Polly and its dependencies into the air-gapped network. Built 2026-11-15 and 2026-11-16. Client tests start the real mock on Kestrel (contract, paging, probe) and real HTTP/HTTPS endpoints with a test CA (redirects, Basic challenges, TLS); API tests swap in a scripted transport through IAdoTransportProvider, and tests/devenv/dev-stack-check.sh proves Test connection end to end against the mock (passed 2026-11-15). A mutation check disabled ten rules one at a time (allowlist, Basic offered, redirects followed, 401 retried, Retry-After uncapped, breaker ignoring 5xx, repeated token, TLS name mismatch, streaming size cap, secret reused across modes); all are caught, after the streaming size test was fixed to use a body of unknown length. Security review: no high findings; the medium one (an Admin can point a connection with Integrated or Windows credentials at any host, which would receive that account's Negotiate/NTLM exchange) is tracked as F-066 by the user's decision. Low follow-ups: recommend Kerberos over NTLM in the install guide (F-064); read the CA bundle with a size cap (about 1 MB); circuit breakers reset on restart (accepted). No new packages; the client test project adds the ASP.NET Core framework reference for Kestrel.

## F-022: Storage and migrations
- Status: done
- Phase: 2
- Acceptance:
  - [x] AdoPulseDbContext in AdoPulse.Data with the first two tables: agent snapshots (profile, collection, pool, agent, status, enabled, busy, version, captured at) and collector runs (profile, collection, job, start, end, item count, error); later features add their own tables (queue, runs, stages) through new migrations
  - [x] The provider comes from configuration (`Database:Provider` = `Sqlite`) and is validated at startup with a specific error, including a refusal of `SqlServer` that points to ADR 0005; connection strings come only from configuration and never appear in logs
  - [x] A SQLite migration set; a test fails if it is missing a migration for the current model
  - [x] `AdoPulse.Api migrate` applies pending migrations and exits, is safe to run twice, and can use its own migrations connection string; the app never migrates at startup unless `Database:MigrateOnStartup` is true, and with pending migrations it refuses to start with a message naming the command
  - [x] Times are stored as UTC, and range queries on them work on SQLite
  - [x] A retention service deletes agent snapshots and collector runs older than their configured windows (defaults 90 and 30 days) in batches, using TimeProvider; it runs daily in the background and can be called directly in tests
  - [x] Migrations and retention are tested against SQLite
- Evidence:
  - test: tests/AdoPulse.Data.Tests/MigrationTests.cs::Migrating_creates_both_tables_and_is_safe_to_repeat
  - test: tests/AdoPulse.Data.Tests/DatabaseOptionsTests.cs::Accepts_sqlite
  - test: tests/AdoPulse.Data.Tests/DatabaseOptionsTests.cs::Rejects_a_missing_or_unknown_provider
  - test: tests/AdoPulse.Data.Tests/DatabaseOptionsTests.cs::Rejects_sql_server_until_its_licensing_review_with_a_pointer_to_the_adr
  - test: tests/AdoPulse.Data.Tests/DatabaseOptionsTests.cs::Requires_a_connection_string_and_never_echoes_it
  - test: tests/AdoPulse.Data.Tests/ConnectionStringLoggingTests.cs::Connection_failures_never_reveal_the_password_in_logs_or_errors
  - test: tests/AdoPulse.Data.Tests/ConnectionStringLoggingTests.cs::Validation_messages_never_echo_the_connection_string
  - test: tests/AdoPulse.Api.Tests/DatabaseStartupTests.cs::Unknown_provider_stops_startup_with_a_specific_error
  - test: tests/AdoPulse.Data.Tests/MigrationTests.cs::Sqlite_migrations_match_the_model
  - test: tests/AdoPulse.Data.Tests/MigrationTests.cs::Sqlite_migrations_store_times_as_utc_ticks
  - test: tests/AdoPulse.Api.Tests/MigrateCommandTests.cs::Applies_migrations_and_is_safe_to_run_twice
  - test: tests/AdoPulse.Api.Tests/MigrateCommandTests.cs::Uses_the_migrations_connection_string_when_set
  - test: tests/AdoPulse.Api.Tests/MigrateCommandTests.cs::Fails_with_exit_code_1_and_a_clear_message_on_bad_configuration
  - test: tests/AdoPulse.Api.Tests/MigrateCommandTests.cs::Reports_what_it_applied
  - test: tests/AdoPulse.Api.Tests/DatabaseStartupTests.cs::App_refuses_to_start_with_pending_migrations_and_names_the_command
  - test: tests/AdoPulse.Api.Tests/DatabaseStartupTests.cs::App_migrates_at_startup_only_when_enabled
  - test: tests/AdoPulse.Api.Tests/DatabaseStartupTests.cs::App_starts_after_the_migrate_command
  - test: tests/AdoPulse.Data.Tests/TimeStorageTests.cs::Times_are_stored_and_read_back_in_utc
  - test: tests/AdoPulse.Data.Tests/TimeStorageTests.cs::Range_queries_and_ordering_work_on_sqlite
  - test: tests/AdoPulse.Data.Tests/TimeStorageTests.cs::Nullable_times_round_trip
  - test: tests/AdoPulse.Data.Tests/RetentionTests.cs::Deletes_rows_older_than_each_window_and_keeps_the_rest
  - test: tests/AdoPulse.Data.Tests/RetentionTests.cs::Cutoff_follows_the_clock
  - test: tests/AdoPulse.Data.Tests/RetentionTests.cs::Deletes_in_batches
  - test: tests/AdoPulse.Data.Tests/DatabaseOptionsTests.cs::Retention_defaults_are_90_and_30_days
  - test: tests/AdoPulse.Api.Tests/DatabaseStartupTests.cs::Runs_daily_retention_in_the_background
- Notes: Criteria changed during the build by the user's decision (option C, 2026-11-14): the original criteria required SQL Server and SQLite migration sets. The license check of shipped packages found two Microsoft-licensed native packages behind the SQL Server driver, so SQL Server is deferred to F-065 (docs/adr/0005-sqlite-only-for-now.md). The earlier draft's SQL Server checks were removed with the provider. Dependencies: Microsoft.EntityFrameworkCore and .Sqlite 10.0.15 (MIT; SQLitePCLRaw 2.1.13, Apache-2.0), .Design 10.0.15 (MIT, design-time only, not shipped), dotnet-ef 10.0.15 (local tool). The API ships 12 third-party packages: 8 MIT, 4 Apache-2.0. Security check: no high or medium findings; low notes for F-064 (absolute database path under IIS, folder permissions for the SQLite file).

## F-023: Collector scheduler
- Status: done
- Phase: 2
- Acceptance:
  - [x] One scheduler runs jobs on a per-job-type interval (`Collector:Jobs:Agents:IntervalSeconds`, default 30, range 10-3600; each job can be disabled); a job never overlaps with itself for the same profile and collection: a run still going when the next is due makes that next run skip, be logged, and be counted; timing uses TimeProvider and is tested deterministically
  - [x] An agents job: for every profile and collection it reads pools and agents (with the assigned request) through the F-021 client and writes one AgentSnapshot per agent (status, enabled, busy, version, captured at); a profile whose last probe found distributed task not available or not permitted is skipped with that reason recorded
  - [x] Every run writes a CollectorRun (profile, collection, job, start, end, item count, and a secret-free error summary from the F-021 error messages); stopping the app marks an in-flight run as stopped
  - [x] A failing profile or collection (refused sign-in, unreachable server, timeout) never stops or delays the others; the F-021 per-profile circuit breaker is shared with Test connection; a run has an overall time limit
  - [x] `GET /api/collector/status` (Viewer) lists per profile, collection, and job: last start, last finish, last success, last error, lag in seconds, interval, and state (`ok`, `late` when there was no success within 3 intervals, `failing`, or `never`); Settings connection cards show it, with loading, empty, error, and data states each tested
  - [x] `Collector:Mode` is `InProcess` (default), `Standalone`, or `Disabled`; the API runs the scheduler only in InProcess; `AdoPulse.Api collector` runs the worker and refuses to start unless the mode is Standalone, so the API and a worker never both collect; an unknown mode fails startup with a specific error
  - [x] The dev stack runs the collector in process: after the mock connection is added, the status API reports a successful agents run with 18 agents, checked by tests/devenv/dev-stack-check.sh
- Evidence:
  - test: tests/AdoPulse.Collector.Tests/SchedulerTests.cs::Each_job_runs_for_every_profile_and_collection_as_soon_as_it_is_seen
  - test: tests/AdoPulse.Collector.Tests/SchedulerTests.cs::A_job_runs_again_only_once_its_interval_has_passed
  - test: tests/AdoPulse.Collector.Tests/SchedulerTests.cs::A_run_still_going_when_the_next_is_due_makes_that_next_run_skip_and_counts_it
  - test: tests/AdoPulse.Collector.Tests/SchedulerTests.cs::A_disabled_job_never_runs
  - test: tests/AdoPulse.Collector.Tests/SchedulerTests.cs::The_agents_interval_comes_from_configuration
  - test: tests/AdoPulse.Collector.Tests/SchedulerTests.cs::Out_of_range_settings_are_refused_with_a_specific_error
  - test: tests/AdoPulse.Collector.Tests/AgentsJobTests.cs::Writes_one_snapshot_per_agent_from_the_mock
  - test: tests/AdoPulse.Collector.Tests/AgentsJobTests.cs::Busy_means_the_agent_had_an_assigned_request
  - test: tests/AdoPulse.Collector.Tests/AgentsJobTests.cs::A_profile_without_agents_and_pools_is_skipped_with_the_reason
  - test: tests/AdoPulse.Data.Tests/CollectorRunStorageTests.cs::A_run_is_stored_without_an_outcome_while_running_and_with_one_when_finished
  - test: tests/AdoPulse.Data.Tests/CollectorRunStorageTests.cs::The_outcomes_are_the_documented_words
  - test: tests/AdoPulse.Data.Tests/MigrationTests.cs::Sqlite_migrations_match_the_model
  - test: tests/AdoPulse.Collector.Tests/RunRecordTests.cs::A_successful_run_records_start_end_count_and_outcome
  - test: tests/AdoPulse.Collector.Tests/RunRecordTests.cs::A_failing_profile_records_a_secret_free_error_and_the_others_still_run
  - test: tests/AdoPulse.Collector.Tests/RunRecordTests.cs::A_slow_profile_does_not_delay_the_others
  - test: tests/AdoPulse.Collector.Tests/RunRecordTests.cs::A_run_that_hangs_is_ended_by_the_time_limit
  - test: tests/AdoPulse.Collector.Tests/RunRecordTests.cs::Stopping_the_collector_marks_an_in_flight_run_as_stopped
  - test: tests/AdoPulse.Collector.Tests/RunRecordTests.cs::An_unexpected_error_is_recorded_by_type_only
  - test: tests/AdoPulse.Collector.Tests/RunRecordTests.cs::A_job_that_does_not_apply_is_recorded_as_skipped_with_its_reason
  - test: tests/AdoPulse.Collector.Tests/StatusTests.cs::A_profile_not_collected_yet_is_never
  - test: tests/AdoPulse.Collector.Tests/StatusTests.cs::A_recent_success_is_ok_with_its_lag_and_item_count
  - test: tests/AdoPulse.Collector.Tests/StatusTests.cs::No_success_within_three_intervals_is_late
  - test: tests/AdoPulse.Collector.Tests/StatusTests.cs::A_failed_last_run_is_failing_with_its_error
  - test: tests/AdoPulse.Collector.Tests/StatusTests.cs::A_skipped_job_says_skipped_with_its_reason
  - test: tests/AdoPulse.Collector.Tests/StatusTests.cs::Overlap_skips_are_reported
  - test: tests/AdoPulse.Api.Tests/Collector/CollectorApiTests.cs::Viewers_see_each_job_for_each_profile_and_collection
  - test: tests/AdoPulse.Api.Tests/Collector/CollectorApiTests.cs::Status_needs_a_signed_in_user
  - test: tests/AdoPulse.Api.Tests/Collector/CollectorApiTests.cs::In_process_the_api_collects_agents_in_the_background
  - test: tests/AdoPulse.Api.Tests/Collector/CollectorApiTests.cs::The_api_runs_the_scheduler_only_in_process
  - test: tests/AdoPulse.Api.Tests/Collector/CollectorApiTests.cs::An_unknown_mode_stops_startup_with_a_specific_error
  - test: tests/AdoPulse.Api.Tests/Collector/CollectorApiTests.cs::The_collector_and_test_connection_share_one_circuit_breaker_per_profile
  - test: tests/AdoPulse.Api.Tests/Collector/CollectorApiTests.cs::A_secret_that_cannot_be_decrypted_fails_the_run_with_a_clear_message
  - test: tests/AdoPulse.Api.Tests/Collector/CollectorCommandTests.cs::It_refuses_to_start_unless_the_mode_is_standalone
  - test: tests/AdoPulse.Api.Tests/Collector/CollectorCommandTests.cs::It_points_to_the_migrate_command_when_the_database_is_not_migrated
  - test: tests/AdoPulse.Api.Tests/Collector/CollectorCommandTests.cs::In_standalone_mode_it_runs_until_stopped
  - test: tests/AdoPulse.Api.Tests/Security/HealthAndEndpointTests.cs::Every_endpoint_has_an_explicit_policy_and_only_health_probes_and_sign_in_are_anonymous
  - test: web/src/features/settings/settings-page.test.tsx::shows the collection status %o
  - test: web/src/features/settings/settings-page.test.tsx::says so while the collection status loads, and when it cannot load
  - test: tests/devenv/dev-stack-check.sh::test_a_connection_to_the_mock_can_be_added_and_listed
  - test: tests/devenv/dev-stack-check.sh::test_the_collector_collects_the_mock_agents
- Notes: Criteria refined and approved 2026-11-16. The standalone worker is a command of the same program (one deployable) and runs as a plain process under systemd or in a container; running it as a Windows service needs Microsoft.Extensions.Hosting.WindowsServices and is left to F-064. Data freshness on every widget stays F-034. Built 2026-11-16. Status has a fifth state, `skipped` (the job does not apply, for example agents and pools not permitted), beyond the four in the criteria; flagged before closing and accepted when the user said to close. Runs are recorded with an outcome (succeeded, failed, stopped, skipped) through a new CollectorRunOutcome migration. The scheduler was made safe to stop after disposal (found by the API tests: the host disposed it before stopping it). A mutation check broke eight rules (overlap allowed, runs in series, skip reason ignored, stop recorded as failed, late threshold loosened, unexpected error message leaking, API collecting when Standalone, worker starting in any mode): seven failed tests outright and one (runs in series) made the slow-profile test hang until a timeout; the run time limit itself was not mutated, as that only hangs. tests/devenv/dev-stack-check.sh collected the mock's 18 agents in process on 2026-11-16. Security review: the status endpoint is Viewer-only and returns only the client's secret-free messages; secrets are decrypted in memory per run; the standalone worker needs the same Data Protection keys as the API (documented). No new packages: the Collector project references the ASP.NET Core shared framework.

## F-024: Dashboard API and typed frontend contract
- Status: done
- Phase: 2
- Acceptance:
  - [x] Ops read endpoints (Viewer) for the connection chosen in the header selector: `GET /api/ops/pools?connectionId=&collection=` returns per pool, from the latest agents snapshot, the counts of total, online, offline, busy, idle (online, enabled, not busy), and disabled agents, plus the snapshot time and the collector state; `GET /api/ops/pools/{poolId}/agents?connectionId=&collection=` returns the latest agents (id, name, status, enabled, busy, version, snapshot time); an unknown connection is 404, bad parameters are 400 with field errors, and no data yet is 200 with an empty list and no snapshot time. Queue, runs, and failures endpoints arrive with F-031 to F-033 through the same contract
  - [x] Built-in OpenAPI (Microsoft.AspNetCore.OpenApi) describes every /api endpoint (request and response shapes, required policy, status codes); the document is written at build time (Microsoft.Extensions.ApiDescription.Server) to `src/AdoPulse.Api/openapi/v1.json`, committed, and not served at runtime outside Development; a test fails if an endpoint lacks a summary or its response types
  - [x] `npm run generate:api` writes `web/src/lib/api-types.ts` from that document with openapi-typescript (dev only); verify.sh regenerates both files and fails if either differs from the committed one; the frontend's zod schemas are checked against the generated types at compile time, so a renamed field breaks the web build
  - [x] `/api/ops` responses carry an ETag computed from the body; a matching If-None-Match gets 304 with no body, only after authorization; `Cache-Control: private, no-cache` keeps shared caches out while browsers revalidate
  - [x] Brotli or gzip compression for `/api/ops` JSON responses over 1 KB, switchable by configuration; limited to these read endpoints so responses that depend on user input or carry security-relevant data are never compressed (BREACH)
- Evidence:
  - test: tests/AdoPulse.Api.Tests/Ops/OpsEndpointTests.cs::Pools_are_summarized_from_the_latest_snapshot_only
  - test: tests/AdoPulse.Api.Tests/Ops/OpsEndpointTests.cs::The_collection_filter_limits_pools_to_one_collection
  - test: tests/AdoPulse.Api.Tests/Ops/OpsEndpointTests.cs::A_pools_agents_come_from_the_latest_snapshot_sorted_by_name
  - test: tests/AdoPulse.Api.Tests/Ops/OpsEndpointTests.cs::With_no_data_yet_the_lists_are_empty_and_there_is_no_snapshot_time
  - test: tests/AdoPulse.Api.Tests/Ops/OpsEndpointTests.cs::An_unknown_connection_is_404
  - test: tests/AdoPulse.Api.Tests/Ops/OpsEndpointTests.cs::A_missing_or_malformed_connection_is_a_field_error
  - test: tests/AdoPulse.Api.Tests/Ops/OpsEndpointTests.cs::A_collection_the_connection_does_not_have_is_a_field_error
  - test: tests/AdoPulse.Api.Tests/Ops/OpsEndpointTests.cs::With_several_collections_the_agents_endpoint_needs_one
  - test: tests/AdoPulse.Api.Tests/Ops/OpsEndpointTests.cs::Viewers_may_read_and_anonymous_requests_are_refused
  - test: tests/AdoPulse.Api.Tests/Documentation/OpenApiTests.cs::The_committed_document_describes_the_ops_endpoints_and_their_shapes
  - test: tests/AdoPulse.Api.Tests/Documentation/OpenApiTests.cs::Every_operation_has_a_summary_its_role_and_its_sign_in_answers
  - test: tests/AdoPulse.Api.Tests/Documentation/OpenApiTests.cs::Every_api_endpoint_declares_a_summary_and_its_responses
  - test: tests/AdoPulse.Api.Tests/Documentation/OpenApiTests.cs::The_document_is_not_served_outside_development
  - test: tests/AdoPulse.Api.Tests/Documentation/OpenApiTests.cs::In_development_the_document_is_served_only_to_signed_in_users
  - test: web/src/lib/api-contract.ts::ApiContract
  - test: verify.sh::generated_unchanged
  - test: tests/AdoPulse.Api.Tests/Ops/OpsCachingTests.cs::Ops_responses_carry_an_etag_and_tell_caches_to_revalidate_privately
  - test: tests/AdoPulse.Api.Tests/Ops/OpsCachingTests.cs::A_matching_if_none_match_gets_304_with_no_body
  - test: tests/AdoPulse.Api.Tests/Ops/OpsCachingTests.cs::A_new_snapshot_changes_the_etag
  - test: tests/AdoPulse.Api.Tests/Ops/OpsCachingTests.cs::A_valid_etag_without_sign_in_gets_401_never_304
  - test: tests/AdoPulse.Api.Tests/Ops/OpsCachingTests.cs::Errors_and_other_endpoints_get_no_etag
  - test: tests/AdoPulse.Api.Tests/Ops/OpsCachingTests.cs::Large_ops_responses_are_compressed
  - test: tests/AdoPulse.Api.Tests/Ops/OpsCachingTests.cs::Small_ops_responses_are_not_compressed
  - test: tests/AdoPulse.Api.Tests/Ops/OpsCachingTests.cs::Other_endpoints_are_never_compressed_however_large
  - test: tests/AdoPulse.Api.Tests/Ops/OpsCachingTests.cs::Compression_can_be_switched_off
  - test: tests/AdoPulse.Api.Tests/Security/HealthAndEndpointTests.cs::Every_endpoint_has_an_explicit_policy_and_only_health_probes_and_sign_in_are_anonymous
- Notes: Criteria refined and approved 2026-11-16, including three dependencies: Microsoft.AspNetCore.OpenApi 10.0.15 (MIT; brings Microsoft.OpenApi 2.13.x, MIT), Microsoft.Extensions.ApiDescription.Server 10.0.15 (MIT, build-time only), and openapi-typescript 7.13.0 (MIT, web dev dependency). No visible UI in this feature; F-030 builds the agents board on these endpoints and adds the fields it needs (current job, last result). Built 2026-11-16. openapi-typescript 7.13.0 declares TypeScript 5 as its peer and no release supports TypeScript 6 yet; web/package.json overrides that peer for this one dev-only tool, and its output is checked by tsc 6. The 27 packages it brings are dev-only: MIT, ISC, Apache-2.0, or MIT OR CC0, plus argparse (Python-2.0), which was already a dev dependency through ESLint. The API's JSON now reads numbers strictly, so the document says number, not number | string. The pools response carries the snapshot time but no lag (lag would change the ETag every second); the reader works out age from asOf. Build-time document generation runs the app with a throwaway offline setup (Documentation/OpenApiDocumentGeneration.cs). The contract check was proven by hand: renaming a field and retyping another in a scratch copy of api-types.ts failed tsc; and a changed endpoint summary failed the verify.sh drift check with the fix to apply. A mutation check broke seven rules (idle ignoring disabled, older snapshots included, ETag never matching, no minimum compression size, compression on every endpoint, unknown collection accepted, a missing summary); all were caught. Security: the document is not served outside Development; compression is limited to /api/ops, whose bodies carry no secrets or user input (BREACH); 304 only after authorization. No UI in this feature; F-030 builds the agents board on these endpoints.

## F-025: Authentication, authorization, and security headers
- Status: done
- Phase: 2
- Acceptance:
  - [x] `Auth:Mode` selects `Negotiate` (Windows auth on IIS or Kestrel) or `DevelopmentLocal` (a fixed dev user with configurable roles); DevelopmentLocal refuses to start outside the Development environment, and an unknown mode fails startup with a specific error
  - [x] Unauthenticated requests get 401 (with `WWW-Authenticate: Negotiate` in Negotiate mode); a fallback policy requires an authenticated user, so an endpoint without a policy fails closed
  - [x] Viewer, Operator, and Admin policies are mapped from configured groups (`Auth:Roles:Viewer`, `:Operator`, `:Admin`), matched case-insensitively; Admin includes Operator, which includes Viewer; a signed-in user in no mapped group gets 403
  - [x] `GET /api/me` (Viewer) returns the user's display name and roles; anonymous `GET /health/live` and `GET /health/ready` return only a status
  - [x] A test enumerates every endpoint and fails if one lacks an explicit policy, if any endpoint other than the health probes allows anonymous access, or if a state-changing endpoint lacks the antiforgery header check
  - [x] Every response, including errors, carries the CSP, X-Content-Type-Options, Referrer-Policy, and Permissions-Policy values from docs/SECURITY.md (frame-ancestors is in the CSP); HSTS is sent only outside Development
  - [x] Requests are rate-limited per user (per IP when anonymous) with configurable limits, answering 429 with Retry-After; the limiter is global, so SignalR hubs (F-026) are covered
  - [x] Errors are ProblemDetails; outside Development they contain no exception messages or stack traces
- Evidence:
  - test: tests/AdoPulse.Api.Tests/Security/AuthModeTests.cs::Development_local_mode_signs_in_the_configured_dev_user
  - test: tests/AdoPulse.Api.Tests/Security/AuthModeTests.cs::Development_local_mode_refuses_to_start_outside_development
  - test: tests/AdoPulse.Api.Tests/Security/AuthModeTests.cs::Unknown_or_missing_mode_fails_startup_with_a_specific_error
  - test: tests/AdoPulse.Api.Tests/Security/AuthModeTests.cs::Development_user_roles_must_be_known_roles
  - test: tests/AdoPulse.Api.Tests/Security/AuthModeTests.cs::Negotiate_mode_challenges_unauthenticated_requests
  - test: tests/AdoPulse.Api.Tests/Security/RoleTests.cs::Configured_groups_map_to_roles_with_the_hierarchy
  - test: tests/AdoPulse.Api.Tests/Security/RoleTests.cs::Membership_in_several_groups_gives_the_union_of_roles
  - test: tests/AdoPulse.Api.Tests/Security/RoleTests.cs::A_signed_in_user_in_no_mapped_group_gets_403
  - test: tests/AdoPulse.Api.Tests/Security/RoleTests.cs::Policies_follow_the_role_hierarchy
  - test: tests/AdoPulse.Api.Tests/Security/RoleTests.cs::Role_claims_cannot_be_injected_through_the_sign_in
  - test: tests/AdoPulse.Api.Tests/Security/HealthAndEndpointTests.cs::Health_probes_are_anonymous_and_return_only_a_status
  - test: tests/AdoPulse.Api.Tests/Security/HealthAndEndpointTests.cs::Health_probes_never_answer_state_changing_methods
  - test: tests/AdoPulse.Api.Tests/Security/HealthAndEndpointTests.cs::Every_endpoint_has_an_explicit_policy_and_only_health_probes_and_sign_in_are_anonymous
  - test: tests/AdoPulse.Api.Tests/Security/HealthAndEndpointTests.cs::Every_state_changing_endpoint_requires_the_antiforgery_header
  - test: tests/AdoPulse.Api.Tests/Security/AntiforgeryHeaderTests.cs::Requests_with_the_header_pass
  - test: tests/AdoPulse.Api.Tests/Security/AntiforgeryHeaderTests.cs::Requests_without_the_header_are_rejected_with_a_problem
  - test: tests/AdoPulse.Api.Tests/Security/SecurityHeadersTests.cs::Every_response_carries_the_security_headers
  - test: tests/AdoPulse.Api.Tests/Security/SecurityHeadersTests.cs::Hsts_is_sent_over_https_only_outside_development
  - test: tests/AdoPulse.Api.Tests/Security/RateLimitTests.cs::Requests_beyond_the_limit_get_429_with_retry_after
  - test: tests/AdoPulse.Api.Tests/Security/RateLimitTests.cs::Each_user_has_their_own_limit
  - test: tests/AdoPulse.Api.Tests/Security/RateLimitTests.cs::Anonymous_requests_are_limited_too
  - test: tests/AdoPulse.Api.Tests/Security/RateLimitTests.cs::Health_probes_are_not_rate_limited
  - test: tests/AdoPulse.Api.Tests/Security/ProblemDetailsTests.cs::Unhandled_errors_are_problem_details_without_internals
  - test: tests/AdoPulse.Api.Tests/Security/ProblemDetailsTests.cs::Status_code_errors_are_problem_details
  - test: tests/AdoPulse.Api.Tests/Security/ProblemDetailsTests.cs::Forbidden_is_a_problem_too
- Notes: Dependency Microsoft.AspNetCore.Authentication.Negotiate 10.0.15 (MIT; brings System.DirectoryServices.Protocols and Microsoft.AspNetCore.Connections.Abstractions, MIT). The API ships 14 third-party packages: 10 MIT, 4 Apache-2.0. Tests run on the in-memory TestServer, which lacks the per-connection item store Negotiate needs; the test factory supplies one (test-only). Real Kestrel was checked by hand: 401 with WWW-Authenticate: Negotiate, all headers, healthy probes. Health probes answer GET and HEAD only. Security review: no high or medium findings; low notes (case-sensitive rate-limit partitions, forwarded headers and HTTPS-only NTLM for F-064). appsettings.Development.json uses DevelopmentLocal (developer, Admin) and MigrateOnStartup.

## F-026: Live updates over SignalR
- Status: planned
- Phase: 2
- Acceptance:
  - [ ] Hub pushes agent, queue, and run deltas after each collector cycle
  - [ ] Client reconnects with backoff and falls back to polling; UI shows connection state
- Evidence:

## F-027: Local accounts with username and password
- Status: done
- Phase: 2
- Acceptance:
  - [x] `Auth:Mode` = `LocalAccounts` with a Users table (new SQLite migration): username (1-64 characters: letters, digits, `.`, `_`, `-`, `@`; unique regardless of case), password hash, roles (Viewer, Operator, Admin; a role includes the roles below it), enabled, must-change-password, failed-attempt count, lockout end, a security stamp that changes on any security-relevant change, a version for optimistic concurrency, and created, updated, and last sign-in times; in this mode roles come only from this table
  - [x] Passwords are hashed with ASP.NET Core's PasswordHasher (PBKDF2; part of the shared framework, no new package) and rehashed on sign-in when the hasher asks; 12-128 characters (`Auth:LocalAccounts:MinimumPasswordLength`, never below 8); rejected when they contain the username, are one repeated character, or appear in an optional blocklist file (`Auth:LocalAccounts:BlockedPasswordsPath`, one per line, case-insensitive), because an air-gapped install cannot query a breach service; errors are per field and never repeat the password
  - [x] `POST /api/auth/sign-in` (anonymous, antiforgery header) returns 204 and sets the session cookie; an unknown user, a wrong password, a disabled account, and a locked account all get the same 401 problem with the same message, and an unknown user still costs one hash; after 5 consecutive failures (configurable) the account locks for 15 minutes (configurable), and a success resets the count
  - [x] The session cookie is HttpOnly, SameSite=Strict, and Secure outside Development, where it is named `__Host-AdoPulse`; it holds only the user id and security stamp, encrypted with Data Protection; sliding idle timeout 30 minutes and absolute lifetime 12 hours (both configurable); it is checked against the database on every request, so disabling a user, changing their roles, or changing or resetting their password ends existing sessions; the API answers a 401 problem (never a redirect) whose type tells the web app to show the sign-in form; `POST /api/auth/sign-out` (signed in, antiforgery header) clears the cookie
  - [x] Users created or reset by an Admin must change their password at the next sign-in; until then only `GET /api/me`, `POST /api/me/password`, and sign-out work (403 problem otherwise); `POST /api/me/password` requires the current password, applies the password rules, and ends the user's other sessions
  - [x] `AdoPulse.Api create-admin --username <name>` reads the password from stdin (never from an argument or environment variable), applies the password rules, refuses an existing username, creates an enabled Admin, exits non-zero with a clear message on error, works in any auth mode, and is audited with the actor `command-line`
  - [x] `/api/admin/users` lists, creates, updates (roles, enabled), resets the password of, and deletes users (Admin, antiforgery header, 409 on a stale version, per-field errors); Admins cannot disable, demote, or delete themselves, and nobody can remove the last enabled Admin; responses never include the hash or the stamp
  - [x] Sign-in has its own rate limit per client IP (default 10 per minute, configurable) on top of the global limit; sign-in succeeded, failed, and locked out, sign-out, password changes, and every user change are audited with who, what, when, and client IP; a failed attempt records the username only when it matches an account; a log-capture test proves a sentinel password never appears in logs, responses, audit entries, or exception messages across sign-in, create, reset, change, and create-admin
  - [x] Web: in LocalAccounts mode a sign-in page appears when sign-in is required and then returns to the page that was asked for; a forced password-change page; a header user menu with the user's name and, in LocalAccounts mode, Sign out; loading, empty, error, and data states each have a test, and the pages are axe-clean
  - [x] AGENTS.md and docs/SECURITY.md allow exactly one more anonymous endpoint, `POST /api/auth/sign-in`, registered only in LocalAccounts mode, and the endpoint test enforces it; `scripts/dev-stack.sh --local-accounts` runs the API in LocalAccounts mode and prints a one-time Admin password
- Evidence:
  - test: tests/AdoPulse.Data.Tests/UserStorageTests.cs::Users_round_trip_with_their_lockout_and_sign_in_state
  - test: tests/AdoPulse.Data.Tests/UserStorageTests.cs::Usernames_are_unique_regardless_of_case
  - test: tests/AdoPulse.Data.Tests/UserStorageTests.cs::Usernames_are_found_regardless_of_case
  - test: tests/AdoPulse.Data.Tests/UserStorageTests.cs::A_stale_user_version_is_detected_on_save
  - test: tests/AdoPulse.Data.Tests/MigrationTests.cs::Sqlite_migrations_match_the_model
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/LocalAccountSettingsTests.cs::LocalAccounts_starts_with_the_defaults
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SessionTests.cs::Roles_are_read_from_the_database_on_every_request
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordPolicyTests.cs::A_long_unrelated_password_passes
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordPolicyTests.cs::Passwords_shorter_than_the_minimum_are_rejected
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordPolicyTests.cs::Exactly_the_minimum_length_passes
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordPolicyTests.cs::Passwords_longer_than_128_characters_are_rejected
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordPolicyTests.cs::Passwords_containing_the_username_are_rejected
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordPolicyTests.cs::One_repeated_character_is_rejected
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordPolicyTests.cs::Blocked_passwords_are_rejected_regardless_of_case
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordPolicyTests.cs::The_blocklist_file_has_one_password_per_line_and_ignores_blank_lines
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordPolicyTests.cs::A_configured_minimum_applies
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordPolicyTests.cs::Messages_never_repeat_the_password
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordPolicyTests.cs::Valid_usernames_pass
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordPolicyTests.cs::Invalid_usernames_are_rejected
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordPolicyTests.cs::Usernames_longer_than_64_characters_are_rejected
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/LocalAccountSettingsTests.cs::A_minimum_password_length_below_8_stops_startup
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/LocalAccountSettingsTests.cs::A_missing_blocklist_file_stops_startup
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/LocalAccountSettingsTests.cs::Lockout_and_session_settings_must_be_positive
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SignInTests.cs::Old_password_hashes_are_upgraded_on_sign_in
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SignInTests.cs::The_right_password_returns_204_and_a_session_that_reaches_the_api
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SignInTests.cs::Usernames_match_regardless_of_case
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SignInTests.cs::Unknown_wrong_disabled_and_locked_all_get_the_same_401
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SignInTests.cs::An_unknown_user_still_costs_one_hash
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SignInTests.cs::Five_failures_in_a_row_lock_the_account_for_15_minutes
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SignInTests.cs::Four_failures_do_not_lock_and_a_success_resets_the_count
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SignInTests.cs::The_lockout_threshold_and_duration_are_configurable
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SignInTests.cs::Sign_in_needs_the_antiforgery_header
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SignInTests.cs::Requests_without_a_session_get_a_sign_in_required_problem_not_a_redirect
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SignInTests.cs::Signed_in_users_without_the_role_get_a_403_problem_not_a_redirect
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SessionTests.cs::Outside_development_the_cookie_is_host_prefixed_httponly_strict_and_secure
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SessionTests.cs::In_development_the_cookie_also_works_over_plain_http
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SessionTests.cs::The_cookie_holds_only_the_user_id_and_security_stamp
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SessionTests.cs::A_renewed_cookie_still_holds_only_the_user_id_and_security_stamp
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SessionTests.cs::A_session_ends_after_30_minutes_without_a_request
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SessionTests.cs::Requests_keep_a_session_alive
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SessionTests.cs::A_session_ends_12_hours_after_sign_in_however_active
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SessionTests.cs::The_timeouts_are_configurable
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SessionTests.cs::A_changed_security_stamp_ends_the_session
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SessionTests.cs::A_disabled_or_deleted_user_loses_the_session
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SessionTests.cs::Sign_out_clears_the_cookie_and_the_old_cookie_no_longer_works
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SessionTests.cs::Sign_out_needs_a_session_and_the_antiforgery_header
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/SessionTests.cs::Other_auth_modes_report_that_sign_out_is_not_available
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordChangeTests.cs::Until_the_password_is_changed_only_me_password_and_sign_out_work
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordChangeTests.cs::Changing_the_password_clears_the_requirement_and_keeps_this_session
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordChangeTests.cs::Changing_the_password_ends_the_users_other_sessions
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordChangeTests.cs::The_current_password_must_be_right
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordChangeTests.cs::The_new_password_must_follow_the_rules
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordChangeTests.cs::The_new_password_must_differ_from_the_current_one
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordChangeTests.cs::Wrong_current_passwords_count_toward_the_lockout_and_end_the_session
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordChangeTests.cs::A_right_current_password_resets_the_failure_count
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/PasswordChangeTests.cs::Password_changes_share_the_sign_in_rate_limit
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/CreateAdminCommandTests.cs::Creates_an_enabled_admin_from_the_password_on_standard_input
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/CreateAdminCommandTests.cs::Works_whatever_the_auth_mode_is
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/CreateAdminCommandTests.cs::Refuses_an_existing_username_regardless_of_case
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/CreateAdminCommandTests.cs::Refuses_a_weak_password_without_echoing_it
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/CreateAdminCommandTests.cs::Refuses_a_password_given_as_an_argument
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/CreateAdminCommandTests.cs::Needs_a_password_on_standard_input
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/CreateAdminCommandTests.cs::Needs_a_username
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/CreateAdminCommandTests.cs::Points_to_the_migrate_command_when_the_database_is_not_migrated
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/UserApiTests.cs::Admins_create_list_update_reset_and_delete_users
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/UserApiTests.cs::A_new_user_signs_in_with_the_temporary_password_and_must_change_it
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/UserApiTests.cs::Responses_never_include_the_hash_or_the_stamp
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/UserApiTests.cs::Validation_errors_come_back_per_field_without_the_password
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/UserApiTests.cs::Duplicate_usernames_are_rejected_regardless_of_case
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/UserApiTests.cs::A_stale_version_gets_409_and_changes_nothing
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/UserApiTests.cs::Admins_cannot_demote_disable_or_delete_themselves
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/UserApiTests.cs::Changing_a_role_or_disabling_a_user_ends_their_sessions
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/UserApiTests.cs::Resetting_a_password_unlocks_the_account_and_ends_its_sessions
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/UserApiTests.cs::Non_admins_cannot_manage_users
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/UserApiTests.cs::Changes_without_the_antiforgery_header_are_rejected
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/LastAdminTests.cs::The_last_enabled_admin_cannot_be_demoted_or_disabled
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/LastAdminTests.cs::The_last_enabled_admin_cannot_be_deleted
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/LastAdminTests.cs::An_admin_can_be_demoted_while_another_enabled_admin_remains
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/AuditAndLimitsTests.cs::Sign_in_has_its_own_limit_per_client_ip
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/AuditAndLimitsTests.cs::The_sign_in_limit_is_configurable
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/AuditAndLimitsTests.cs::Sign_ins_lockouts_and_sign_outs_are_audited_with_the_client_ip
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/AuditAndLimitsTests.cs::A_failed_attempt_for_an_unknown_name_never_records_the_name
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/AuditAndLimitsTests.cs::User_changes_are_audited_by_the_admin_who_made_them
  - test: tests/AdoPulse.Api.Tests/LocalAccounts/AuditAndLimitsTests.cs::Passwords_never_reach_logs_responses_or_the_audit_log
  - test: web/src/features/auth/sign-in-page.test.tsx::asks for sign-in instead of the app, then shows the page that was asked for
  - test: web/src/features/auth/sign-in-page.test.tsx::shows the one failure message and keeps the username
  - test: web/src/features/auth/sign-in-page.test.tsx::explains when there were too many attempts
  - test: web/src/features/auth/sign-in-page.test.tsx::disables the form while signing in
  - test: web/src/features/auth/sign-in-page.test.tsx::asks for both fields before sending anything
  - test: web/src/features/auth/sign-in-page.test.tsx::does not mistake a Windows sign-in failure for a form sign-in
  - test: web/src/features/auth/sign-in-page.test.tsx::is accessible
  - test: web/src/features/auth/change-password-page.test.tsx::asks for a new password before anything else, then shows the page that was asked for
  - test: web/src/features/auth/change-password-page.test.tsx::checks that the new passwords match before sending
  - test: web/src/features/auth/change-password-page.test.tsx::shows the API field errors under the fields
  - test: web/src/features/auth/change-password-page.test.tsx::shows an error when the change fails for another reason
  - test: web/src/features/auth/change-password-page.test.tsx::disables the form while saving
  - test: web/src/features/auth/change-password-page.test.tsx::offers to sign out instead
  - test: web/src/features/auth/change-password-page.test.tsx::is accessible
  - test: web/src/features/auth/user-menu.test.tsx::shows who is signed in
  - test: web/src/features/auth/user-menu.test.tsx::offers no sign-out when the sign-in is not a local account
  - test: web/src/features/auth/user-menu.test.tsx::signs out a local account and then asks for sign-in
  - test: web/src/features/auth/user-menu.test.tsx::says so when signing out fails
  - test: web/src/features/auth/user-menu.test.tsx::shows nothing about the user while loading or when the user cannot be loaded
  - test: web/src/lib/api-client.test.ts::keeps the problem type so callers can tell problems apart
  - test: tests/AdoPulse.Api.Tests/Security/HealthAndEndpointTests.cs::Every_endpoint_has_an_explicit_policy_and_only_health_probes_and_sign_in_are_anonymous
  - test: tests/AdoPulse.Api.Tests/Security/HealthAndEndpointTests.cs::Every_state_changing_endpoint_requires_the_antiforgery_header
  - test: tests/devenv/dev-stack-check.sh::test_without_a_session_the_api_asks_for_sign_in
  - test: tests/devenv/dev-stack-check.sh::test_the_printed_admin_signs_in_through_the_proxy
  - test: tests/devenv/dev-stack-check.sh::test_a_connection_to_the_mock_can_be_added_and_listed
- Notes: Requested 2026-11-15 so AdoPulse can be used outside a Windows domain; form login with a session cookie rather than HTTP Basic (no logout, password on every request). SSO (OIDC) builds on the same session later. Criteria refined and approved 2026-11-15, including the anonymous sign-in endpoint (a change to the security non-negotiables) and moving the Users page to F-028. Built 2026-11-15. Sign-out ends all of a user's sessions (it changes the security stamp), so a copied cookie stops working too. The security review found one medium issue, fixed in this feature with the user's approval: wrong current passwords on POST /api/me/password now count toward the lockout (which also ends every session) and share sign-in's rate limit. Low findings left for follow-ups: anyone who knows a username can lock it with five wrong passwords (the usual trade-off; an Admin reset unlocks it); behind a reverse proxy the per-IP sign-in limit becomes global until forwarded headers are configured (F-064); two Admins demoting each other at the same instant could leave none (recover with create-admin); the hidden terminal prompt of create-admin is not covered by an automated test (piped input is); audit retention is not defined. The user-management API tests were written after the service code; a mutation check (eight rules disabled one at a time) confirmed each is caught. tests/devenv/dev-stack-check.sh runs in the dev container, not in verify.sh; it passed in both modes on 2026-11-15, and the user signed in through the browser. verify.sh's anonymous-endpoint rule now allows exactly src/AdoPulse.Api/Auth/LocalAccounts/AuthEndpoints.cs besides the health folders. No new dependencies (PasswordHasher is part of the ASP.NET Core shared framework). One full verify.sh run on 2026-11-15 failed in the .NET test step while the preview stack ran alongside; the failing test was not captured, and six later runs (four Debug, two full gates in Release) passed. If it returns, capture the test name before changing anything.

## F-028: Users page for local accounts
- Status: planned
- Phase: 2
- Acceptance:
  - [ ] Settings > Users (Admin) lists local users and supports add, edit roles, enable or disable, reset password, and delete with a confirmation, using the F-027 API, with inline validation errors from the API
  - [ ] The rules F-027 enforces (no self-demotion, the last Admin) are explained in the UI when the API refuses
  - [ ] Shown only in LocalAccounts mode; loading, empty, error, and data states each have a test, and the page is axe-clean
- Evidence:
- Notes: Split from F-027 on 2026-11-15 to keep F-027 reviewable.

## F-029: Automatic collection discovery
- Status: planned
- Phase: 2
- Acceptance:
  - [ ] Refine at start, after the endpoint is confirmed: the Azure DevOps Server REST operation that lists project collections (method, URL, api-version, response fields, required permission) is confirmed from an official source or a masked response captured from a real server, and recorded in docs/MOCK-ADO.md
  - [ ] Refine at start: the mock serves that operation from its scenario, including a permission-denied case
  - [ ] Refine at start: a Server profile may leave Collections empty, meaning every collection the account can see; the F-021 client discovers them and refreshes the list on a schedule
  - [ ] Refine at start: when discovery is denied or unavailable, Settings says so and asks for the collections to be entered; Azure DevOps Services profiles never ask for collections (the organization is in the URL, F-062)
- Evidence:
- Notes: Requested 2026-11-15 after the F-020 UI review. Blocked until the collections-list endpoint is confirmed: it was not found in Microsoft's REST 7.0 reference (the pages tried return 404, and the Core index lists only projects and teams), and the project rules forbid building on unconfirmed ADO behavior. Until then Collections stays required (F-020).

## F-066: Restrict which hosts connections may reach
- Status: planned
- Phase: 2
- Acceptance:
  - [ ] Refine at start: an optional operator setting `AzureDevOps:AllowedHosts` (configuration only, not editable in the UI); when set, a connection profile may target only those hosts (exact host names, optional port), enforced when a profile is saved or seeded and again in the client before any request
  - [ ] Refine at start: when not set, behavior is unchanged, and the Settings page says that any host is allowed; profiles saved earlier that fall outside a newly set list are flagged and not called
  - [ ] Refine at start: tests prove that Integrated and Windows credentials are never offered to a host outside the list
- Evidence:
- Notes: From the F-021 security review (2026-11-16, medium): with Integrated or Windows credentials, a compromised Admin account could point a connection at a host it controls and capture or relay the service account's NTLM exchange. The user chose to track it as a follow-up rather than fix it inside F-021.

# Phase 3: Ops board

## F-030: Agents and pools board
- Status: done
- Phase: 3
- Acceptance:
  - [x] The Agents page (`/agents`) shows the connection chosen in the header selector: one card per pool with total, online, offline, busy, idle, and disabled agents (from `GET /api/ops/pools`), grouped by collection when there are several, refreshed every 15 seconds; choosing a card shows that pool's agents, the first pool by default
  - [x] Agent snapshots also keep the current job (pipeline name, run number, started at), the last finished job (result, finished at), and when the status last changed, from the 7.0 agent fields assignedRequest, lastCompletedRequest, and statusChangedOn (new migration); the agents job fills them and `GET /api/ops/pools/{poolId}/agents` returns them; the OpenAPI document, generated types, and contract are updated
  - [x] An agent table for the chosen pool with name, status (online, offline, disabled), version, current job (pipeline and run, and since when), last job result with its finish time, and time offline (from when the status changed); sortable by each column and filterable by name (TanStack Table 8.21.3); keyboard-usable and axe-clean
  - [x] Version drift: the most common version in a pool is its baseline (on a tie, the highest version); agents on another version are marked older or newer than the baseline, and the pool card shows how many differ
  - [x] States, each with a test: no connection chosen (pointing to Settings), not collected yet, loading, error with retry, empty pool, data, and stale (collector late or failing: a banner with the data's age and the collector state, while the last data stays visible)
  - [x] With the dev stack and the mock connection added, the API through the dev proxy reports the mock's 2 pools and 18 agents with jobs filled in, checked by tests/devenv/dev-stack-check.sh; the user reviews the page as the UI checkpoint
- Evidence:
  - test: web/src/features/agents/agents-page.test.tsx::shows a chip per pool sorted by name with its agent count, and All by default
  - test: web/src/features/agents/agents-page.test.tsx::groups the chips by collection when the connection has several
  - test: web/src/features/agents/agents-page.test.tsx::shows every pool with a Pool column under All, and one pool without it
  - test: web/src/features/agents/agents-page.test.tsx::moves the choice with the arrow keys, keeping only the chosen chip in the tab order
  - test: web/src/features/agents/agents-page.test.tsx::switching pools makes no new request: one list serves every pool
  - test: web/src/features/agents/agents-page.test.tsx::switches between pools and back again without getting stuck
  - test: web/src/features/agents/agents-page.test.tsx::follows the connection chosen in the header
  - test: tests/AdoPulse.Collector.Tests/AgentsJobTests.cs::The_current_job_the_last_job_and_the_status_change_are_kept
  - test: tests/AdoPulse.Collector.Tests/AgentsJobTests.cs::Writes_one_snapshot_per_agent_from_the_mock
  - test: tests/AdoPulse.Api.Tests/Ops/OpsEndpointTests.cs::Agents_come_with_their_current_job_last_job_and_status_change
  - test: tests/AdoPulse.Api.Tests/Ops/OpsEndpointTests.cs::Version_drift_is_reported_per_pool_and_per_agent
  - test: tests/AdoPulse.Api.Tests/Documentation/OpenApiTests.cs::The_committed_document_describes_the_ops_endpoints_and_their_shapes
  - test: tests/AdoPulse.Data.Tests/MigrationTests.cs::Sqlite_migrations_match_the_model
  - test: web/src/lib/api-contract.ts::ApiContract
  - test: tests/AdoPulse.Api.Tests/Ops/VersionDriftTests.cs::The_most_common_version_is_the_baseline
  - test: tests/AdoPulse.Api.Tests/Ops/VersionDriftTests.cs::On_a_tie_the_highest_version_is_the_baseline
  - test: tests/AdoPulse.Api.Tests/Ops/VersionDriftTests.cs::Versions_compare_number_by_number_not_as_text
  - test: tests/AdoPulse.Api.Tests/Ops/VersionDriftTests.cs::Each_agent_is_older_newer_or_level_with_the_baseline
  - test: tests/AdoPulse.Api.Tests/Ops/VersionDriftTests.cs::A_pool_with_no_readable_versions_has_no_baseline
  - test: web/src/features/agents/agents-page.test.tsx::shows the agents' job, last result, and time offline
  - test: web/src/features/agents/agents-page.test.tsx::sorts by a column and says which way
  - test: web/src/features/agents/agents-page.test.tsx::filters the agents by name
  - test: web/src/features/agents/agents-page.test.tsx::is accessible with data
  - test: web/src/features/agents/agents-page.test.tsx::marks agents on another version against their own pool's baseline and counts them
  - test: web/src/features/agents/agents-page.test.tsx::asks Admins to add a connection when there is none
  - test: web/src/features/agents/agents-page.test.tsx::tells other users to ask an administrator for a connection
  - test: web/src/features/agents/agents-page.test.tsx::says when the agents have not been collected yet
  - test: web/src/features/agents/agents-page.test.tsx::shows a loading state while the pools load
  - test: web/src/features/agents/agents-page.test.tsx::shows an error with a retry that recovers
  - test: web/src/features/agents/agents-page.test.tsx::says when there are no agents, without a donut
  - test: web/src/features/agents/agents-page.test.tsx::warns when the collector is %s and keeps showing the last data
  - test: tests/devenv/dev-stack-check.sh::test_the_agents_board_shows_the_mock_pools_and_jobs
- Notes: Criteria refined and approved 2026-11-16, including one dependency: @tanstack/react-table 8.21.3 (MIT; brings @tanstack/table-core 8.21.3, MIT). The user chose the mature 8.x line over 9.3.1, which adds three more packages (@tanstack/react-store, @tanstack/store, use-sync-external-store) for no gain here; a later move to 9.x would be its own feature. Live push instead of polling comes with F-026. Built 2026-11-16. Version drift is computed in the API, a change from the plan: the pool card's count needs every agent's version, so the pools and agents endpoints return the baseline, the drifted count, and each agent's older/newer. The user found a freeze in the browser when switching back to a pool already shown: the table passed TanStack Table 8 a new column-filter array on every render, and each recompute queued a page-index reset and another render. Fixed by a stable filter value, autoResetPageIndex off (no pagination), and a fresh table per pool; the cause was confirmed in TanStack Table's source, but jsdom does not reproduce the loop, so the user's browser check on 2026-11-16 is the evidence (a jsdom test was tried, passed with the bug present, and was removed). At the user's suggestion the chosen pool card is clearly highlighted (accent border, glow, tint, and a Selected label); data loaded in the last 10 seconds is reused when switching pools (the user saw many requests in DevTools; the cancelled ones there are abandoned loads and StrictMode's development-only double mount). One lint rule (react-hooks/incompatible-library) is disabled on one line with the reason: the React Compiler cannot memoize TanStack Table 8, and the app does not use the compiler. A mutation check broke seven rules (current job dropped, tie-break lowest, older/newer swapped, no Selected label, no reuse, late not warned, filter ignored); all were caught. tests/devenv/dev-stack-check.sh passed on 2026-11-16 with 2 pools, 18 agents, and agents with jobs. Superseded in part by F-036 (2026-11-17): the clickable pool cards became pool chips with "All" as the default, and the per-pool agents request became one all-agents request; the evidence entries for those behaviours now point to the tests that prove the replacement behaviour.

## F-031: Queue depth and wait time
- Status: done
- Phase: 3
- Acceptance:
  - [x] A queue collector job (default every 30 seconds, `Collector:Jobs:Queue`) reads each pool's job requests (`pools/{poolId}/jobrequests`) for every profile and collection and records a queue snapshot per pool (jobs queued, that is not yet assigned, and jobs running) and each job's wait (queued until assigned) once, when it is assigned; new tables by migration, kept 90 days by default (configurable) through the retention service; profiles whose last probe found distributed task not available or not permitted are skipped
  - [x] `GET /api/ops/queue?connectionId=&collection=` (Viewer) returns per pool the jobs queued now, running now, and the longest current wait, with the snapshot time and freshness; `GET /api/ops/queue/waits?connectionId=&collection=&range=1h|6h|24h|7d&poolId=` returns p50 and p95 wait per slice (5 minutes, 15 minutes, 1 hour, or 6 hours for the four ranges) with the job count, no percentiles for empty slices, and a 400 field error for an unknown range; both with the F-024 ETag and compression
  - [x] The Queue page (`/queue`) for the connection chosen in the header: a card per pool with queued now, running, and longest wait, refreshed every 15 seconds; a line chart of p50 and p95 wait over a chosen range (1h, 6h, 24h by default, 7d) for all pools or one pool, built with Apache ECharts from modular imports; the chart has a text label and a "Show as table" view with the same numbers
  - [x] States, each with a test: no connection, not collected yet, loading, error with retry, no jobs in the range, data, and stale (collector late or failing, with the last data still shown)
  - [x] With the dev stack and the mock connection added, the queue endpoints through the dev proxy report the mock's 2 pools and wait data within 3 minutes, checked by tests/devenv/dev-stack-check.sh; the user reviews the page as the UI checkpoint
- Evidence:
  - test: tests/AdoPulse.Collector.Tests/QueueJobTests.cs::Counts_queued_and_running_jobs_per_pool_and_the_oldest_queued_time
  - test: tests/AdoPulse.Collector.Tests/QueueJobTests.cs::Records_each_assigned_jobs_wait_once_and_never_again
  - test: tests/AdoPulse.Collector.Tests/QueueJobTests.cs::A_queued_job_gets_its_wait_once_an_agent_takes_it
  - test: tests/AdoPulse.Collector.Tests/QueueJobTests.cs::A_clock_skewed_assignment_before_queueing_counts_as_no_wait
  - test: tests/AdoPulse.Collector.Tests/QueueJobTests.cs::A_profile_without_agents_and_pools_is_skipped
  - test: tests/AdoPulse.Collector.Tests/QueueJobTests.cs::Is_registered_with_a_30_second_default_and_its_own_settings
  - test: tests/AdoPulse.Collector.Tests/QueueJobTests.cs::Refuses_an_interval_out_of_range
  - test: tests/AdoPulse.Collector.Tests/QueueJobTests.cs::Reads_both_pools_from_the_mock
  - test: tests/AdoPulse.Data.Tests/QueueStorageTests.cs::Queue_snapshots_and_job_waits_round_trip
  - test: tests/AdoPulse.Data.Tests/QueueStorageTests.cs::A_job_request_is_stored_once_per_pool
  - test: tests/AdoPulse.Data.Tests/QueueStorageTests.cs::The_same_request_id_may_appear_in_another_pool
  - test: tests/AdoPulse.Data.Tests/QueueStorageTests.cs::Retention_removes_old_queue_snapshots_and_job_waits
  - test: tests/AdoPulse.Data.Tests/QueueStorageTests.cs::Retention_windows_must_be_at_least_a_day
  - test: tests/AdoPulse.Data.Tests/QueueStorageTests.cs::Both_windows_default_to_90_days
  - test: tests/AdoPulse.Api.Tests/Collector/CollectorApiTests.cs::Viewers_see_each_job_for_each_profile_and_collection
  - test: tests/AdoPulse.Api.Tests/Ops/WaitSlicesTests.cs::Percentiles_use_the_nearest_rank
  - test: tests/AdoPulse.Api.Tests/Ops/WaitSlicesTests.cs::Each_range_has_its_slice_length_and_count
  - test: tests/AdoPulse.Api.Tests/Ops/WaitSlicesTests.cs::The_window_ends_with_the_slice_that_holds_now_aligned_to_the_clock
  - test: tests/AdoPulse.Api.Tests/Ops/WaitSlicesTests.cs::Six_hour_slices_start_at_midnight_and_every_six_hours_utc
  - test: tests/AdoPulse.Api.Tests/Ops/WaitSlicesTests.cs::Unknown_ranges_are_refused
  - test: tests/AdoPulse.Api.Tests/Ops/WaitSlicesTests.cs::Waits_fall_into_their_slice_and_empty_slices_have_no_percentiles
  - test: tests/AdoPulse.Api.Tests/Ops/WaitSlicesTests.cs::Waits_outside_the_window_are_ignored
  - test: tests/AdoPulse.Api.Tests/Ops/QueueEndpointTests.cs::The_queue_comes_from_the_latest_snapshot_per_pool
  - test: tests/AdoPulse.Api.Tests/Ops/QueueEndpointTests.cs::A_connection_never_collected_has_no_pools_and_no_as_of
  - test: tests/AdoPulse.Api.Tests/Ops/QueueEndpointTests.cs::Waits_are_sliced_with_p50_and_p95_over_the_chosen_range
  - test: tests/AdoPulse.Api.Tests/Ops/QueueEndpointTests.cs::The_range_defaults_to_24_hours
  - test: tests/AdoPulse.Api.Tests/Ops/QueueEndpointTests.cs::Waits_can_be_narrowed_to_one_pool
  - test: tests/AdoPulse.Api.Tests/Ops/QueueEndpointTests.cs::Other_connections_and_collections_are_not_mixed_in
  - test: tests/AdoPulse.Api.Tests/Ops/QueueEndpointTests.cs::An_unknown_range_is_a_field_error
  - test: tests/AdoPulse.Api.Tests/Ops/QueueEndpointTests.cs::A_pool_in_a_connection_with_several_collections_needs_a_collection
  - test: tests/AdoPulse.Api.Tests/Ops/QueueEndpointTests.cs::A_missing_connection_is_a_field_error_and_an_unknown_one_is_404
  - test: tests/AdoPulse.Api.Tests/Ops/QueueEndpointTests.cs::Viewers_may_read_with_an_etag_and_anonymous_requests_are_refused
  - test: web/src/features/queue/queue-page.test.tsx::shows a card per pool with queued, running, and the longest wait
  - test: web/src/features/queue/queue-page.test.tsx::draws the wait chart with a label that says what it shows
  - test: web/src/features/queue/queue-page.test.tsx::shows the same numbers as a table on request
  - test: web/src/features/queue/queue-page.test.tsx::asks for the chosen range, 24 hours by default
  - test: web/src/features/queue/queue-page.test.tsx::narrows the chart to the pool chosen with the chips, and keeps it in the address
  - test: web/src/features/queue/queue-page.test.tsx::has no serious accessibility violations with data
  - test: web/src/features/queue/wait-chart-options.test.ts::draws p50 solid and p95 dashed in the theme colors
  - test: web/src/features/queue/wait-chart-options.test.ts::plots each slice at its start and leaves empty slices as gaps
  - test: web/src/features/queue/wait-chart-options.test.ts::uses one time axis over the whole range and one value axis labelled as waits
  - test: web/src/features/queue/wait-chart-options.test.ts::has a legend for both lines and a tooltip drawn in the chart, not as injected HTML
  - test: web/src/features/queue/format.test.ts::shows %f seconds as %s
  - test: web/src/features/queue/queue-page.test.tsx::asks Admins to add a connection when there is none
  - test: web/src/features/queue/queue-page.test.tsx::tells other users to ask an administrator for a connection
  - test: web/src/features/queue/queue-page.test.tsx::shows a loading state while the queue loads
  - test: web/src/features/queue/queue-page.test.tsx::offers a retry when the queue fails to load
  - test: web/src/features/queue/queue-page.test.tsx::says when the queue has not been collected yet
  - test: web/src/features/queue/queue-page.test.tsx::says when no jobs were assigned in the range
  - test: web/src/features/queue/queue-page.test.tsx::offers a retry when the wait times fail to load
  - test: web/src/features/queue/queue-page.test.tsx::warns when the data is stale and still shows it
  - test: web/src/features/settings/settings-page.test.tsx::Queue: collected 5 s ago (3 records)
  - test: tests/devenv/dev-stack-check.sh::test_the_queue_shows_the_mock_pools_and_wait_times
  - review: the Queue page was offered for review in the dev stack preview at the UI checkpoint; the user approved closing with no changes requested (2026-11-17)
  - gate: ./verify.sh full mode VERIFIED (2026-11-17)
- Notes: Criteria refined and approved 2026-11-17, including dependencies echarts 6.1.0 (Apache-2.0), zrender 6.1.0 (BSD-3-Clause), and tslib 2.3.0 (0BSD), which ships at run time inside the web bundle (ADR 0004 amended to cover that). The job requests route is not documented on Microsoft Learn for 7.0; it is used as the mock implements it (F-012) and stays an open question in docs/MOCK-ADO.md. The default mock scenario usually has free agents, so waits are short; the `large` scenario shows real queues. Security review 2026-11-17: no high or medium findings; low notes: the 7-day wait query loads the range's rows into memory (fine at expected volumes; pre-aggregate per slice if needed), the job requests list size on a real server is unknown (bounded by the response size cap), and pool names are not trimmed to their 256-character column (as in the agents job; matters for SQL Server, ADR 0005). Existing tests that assumed the agents job was the only job now scope to it or expect both jobs, with no assertion removed. Settings labels the new job "Queue". Mutation check 2026-11-17: 8 of 8 caught, after two tests were strengthened (every run must succeed when waits repeat; a job wait inside its own window but outside the queue window must be kept). Superseded in part by F-036 (2026-11-17): the Queue page's pool dropdown became pool chips kept in the address; the evidence entries for those behaviours now point to the tests that prove the replacement behaviour.

## F-032: Running pipelines with stage progress
- Status: planned
- Phase: 3
- Depends on: F-013
- Acceptance:
  - [ ] A builds collector job (`Collector:Jobs:Builds`, default every 60 seconds) reads, per project of each profile and collection, the builds in progress (`statusFilter=inProgress`) with their timelines, and records each completed build once (project, definition id and name, build number, queue, start, and finish times, result) so typical durations come from history; the first run reads the last 7 days (`minTime`), later runs only what is new; the person who requested a build is not stored; new tables by migration, kept 90 days by default (configurable) through the retention service; profiles whose last probe found builds not available or not permitted are skipped
  - [ ] `GET /api/ops/runs/running?connectionId=&collection=&project=` (Viewer; ETag and compression; field errors and 404 as the other Ops endpoints) returns per running build: project, pipeline name, build number, start time, its stages in timeline order each with state and result, the typical duration (median of the definition's last 20 succeeded builds, at least 3, otherwise none), a stuck flag (elapsed more than twice the typical duration; never without a typical duration), and a link to the run in Azure DevOps built from the profile's base URL, collection, and project (`/_build/results?buildId=`), with freshness per collection
  - [ ] The Pipelines page (`/pipelines`) for the connection chosen in the header lists running pipelines, longest running first: a stage strip where each stage shows its state with an icon and text (pending, running, succeeded, failed, canceled, skipped), elapsed time against the typical duration, a "Stuck" mark (icon and text), the link to the run, and a project filter kept in the address (`?project=`); refreshed every 15 seconds
  - [ ] States, each with a test: no connection, not collected yet, loading, error with retry, nothing running, data, and stale (collector late or failing, with the last data still shown); axe-clean in both themes
  - [ ] With the dev stack and the mock connection added, the running-pipelines endpoint through the dev proxy reports mock builds with stages within 3 minutes, checked by tests/devenv/dev-stack-check.sh; the user reviews the page as the UI checkpoint
- Evidence:
- Notes: Criteria refined and approved 2026-11-17 (parallel track with F-040, built after F-013). Typical duration and the stuck rule are defaults documented in docs/ARCHITECTURE.md. Who requested a build is left out on purpose (personal data; F-050 decides what named detail is shown and to whom).

## F-033: Failed pipelines
- Status: planned
- Phase: 3
- Acceptance:
  - [ ] Failures in the last 24 hours and 7 days with failing stage and task, filterable by project and definition
  - [ ] Deep link to the run in Azure DevOps
- Evidence:

## F-034: Data freshness indicators and live status
- Status: planned
- Phase: 3
- Acceptance:
  - [ ] Every Ops widget shows its data's "as of" time ("updated 12 s ago", ticking each second without refetching) and turns to a warning state when the collector for its data is late or failing (from the collector status, F-023)
  - [ ] The header shows one status for the chosen connection: a dot plus a word, "Live" (all jobs ok), "Late" (any late), "Failing" (any failing), or "Not collected yet"; never color alone; hovering or focusing it lists each job and collection with its state and last collection time
  - [ ] The header shows the current time and date next to the breadcrumb, in the viewer's time zone, updated each minute
  - [ ] States, each with a test: no connection, loading, error (status unknown, shown as such, never as Live), and each of the four statuses; axe-clean in both themes
- Evidence:
- Notes: Refined and approved 2026-11-17 from the Ref/UIRef screenshots (the "Live" pill and clock in the header). When F-026 lands, "Live" also requires the live connection to be up.

## F-035: Collapsible icon-rail sidebar with count badges
- Status: planned
- Phase: 3
- Acceptance:
  - [ ] The sidebar collapses to an icon rail and expands again with a button (aria-expanded) and the shortcut Ctrl+B / Cmd+B; the choice is kept per browser (localStorage, read safely), and below 768 px the sidebar is the rail by default
  - [ ] In the rail, every item keeps its accessible name (the area title) and shows a tooltip on hover and keyboard focus; the active area stays marked by more than color
  - [ ] Count badges, from data the app already loads for the chosen connection (no new endpoint, refreshed with the existing 15-second queries): Agents shows offline agents, Queue shows queued jobs; a badge is hidden at zero and while loading or on error, shows "99+" above 99, and is part of the link's accessible name ("Agents, 3 offline")
  - [ ] Badges for areas built later (Failures, F-033) are added by those features; this one documents the pattern in docs/CONVENTIONS.md
  - [ ] Render tests for expanded, collapsed, persisted, and small-screen states and for each badge rule; keyboard-only use and axe-clean in both themes
- Evidence:
- Notes: Approved 2026-11-17, from the Ref/UIRef screenshots (slim dark icon rail with tooltips and badges). Adapted to the AdoPulse brand, not copied.

## F-036: Pool filter chips and pool capacity donut
- Status: done
- Phase: 3
- Depends on: F-030, F-031
- Acceptance:
  - [x] On the Agents and Queue pages, pool choice is a row of filter chips: "All" plus one chip per pool sorted by name, each with its count (agents on Agents, queued jobs on Queue), and a warning mark (icon and text, not color alone) on pools with offline agents; keyboard-usable as a single-choice group (radio semantics), wrapping on small screens, grouped by collection when there are several. The choice is kept in the address (`?pool=Collection/Id`), so a reload or a shared link keeps it; a pool that no longer exists falls back to "All" with a short note
  - [x] On Agents the chips replace the clickable pool cards and "All" is the default. `GET /api/ops/agents?connectionId=&collection=` (Viewer; ETag and compression; field errors and 404 as the other Ops endpoints) returns every agent of the latest snapshot with its collection, pool id, and pool name and the same fields as the pool agents endpoint, version drift judged within each agent's own pool; the agent table for "All" has a Pool column, and the table shows 25 rows per page with paging controls, keeping sort and name filter
  - [x] The Agents page has a capacity donut for the chosen pool or all pools: busy, idle, offline, and disabled agents with the total in the middle and a "Live" or stale badge from the freshness of the chosen pool's collection; built with the existing ECharts wrapper plus the pie chart module (no new package); the version drift count from the old pool cards is shown beside it
  - [x] Beside the donut, a legend list with each state's count and a small bar; the donut has a text label and the legend is its text equivalent; the state colors come from theme tokens, are checked for color-blind separation and contrast in both themes, and are never the only signal
  - [x] States, each with a test: no agents, one state only (a full ring), data, and stale; choosing a chip changes the agent table, the donut, and on Queue the wait chart request; the address keeps the choice
  - [x] axe-clean in both themes; the user reviews both pages as the UI checkpoint
- Evidence:
  - test: web/src/features/agents/agents-page.test.tsx::shows a chip per pool sorted by name with its agent count, and All by default
  - test: web/src/features/agents/agents-page.test.tsx::moves the choice with the arrow keys, keeping only the chosen chip in the tab order
  - test: web/src/features/agents/agents-page.test.tsx::groups the chips by collection when the connection has several
  - test: web/src/features/agents/agents-page.test.tsx::keeps the chosen pool in the address and reads it back
  - test: web/src/features/agents/agents-page.test.tsx::falls back to all pools with a note when the linked pool is gone
  - test: web/src/features/queue/queue-page.test.tsx::counts queued jobs on the chips and marks pools with offline agents
  - test: web/src/features/queue/queue-page.test.tsx::narrows the chart to the pool chosen with the chips, and keeps it in the address
  - test: web/src/features/queue/queue-page.test.tsx::opens on the pool named in the address
  - test: tests/AdoPulse.Api.Tests/Ops/AllAgentsEndpointTests.cs::Every_agent_of_the_latest_snapshot_comes_with_its_pool
  - test: tests/AdoPulse.Api.Tests/Ops/AllAgentsEndpointTests.cs::Version_drift_is_judged_within_each_agents_own_pool
  - test: tests/AdoPulse.Api.Tests/Ops/AllAgentsEndpointTests.cs::The_collection_filter_limits_agents_to_one_collection
  - test: tests/AdoPulse.Api.Tests/Ops/AllAgentsEndpointTests.cs::With_no_data_yet_the_list_is_empty
  - test: tests/AdoPulse.Api.Tests/Ops/AllAgentsEndpointTests.cs::Bad_input_is_a_field_error_and_an_unknown_connection_is_404
  - test: tests/AdoPulse.Api.Tests/Ops/AllAgentsEndpointTests.cs::Viewers_may_read_with_an_etag_and_anonymous_requests_are_refused
  - test: web/src/features/agents/agents-page.test.tsx::shows every pool with a Pool column under All, and one pool without it
  - test: web/src/features/agents/agents-page.test.tsx::switching pools makes no new request: one list serves every pool
  - test: web/src/features/agents/agents-page.test.tsx::shows 25 agents per page with paging that resets when the filter changes
  - test: web/src/features/agents/agents-page.test.tsx::goes back to the first page when a filter still spans several pages
  - test: web/src/features/agents/agents-page.test.tsx::marks agents on another version against their own pool's baseline and counts them
  - test: web/src/features/agents/agents-page.test.tsx::shows an error with a retry when the agent list fails
  - test: web/src/features/agents/agents-page.test.tsx::draws the capacity donut with a label and a legend that give the same numbers
  - test: web/src/features/agents/capacity-options.test.ts::gives each agent one state: disabled, then offline, then busy, otherwise idle
  - test: web/src/features/agents/capacity-options.test.ts::draws a ring with one slice per state in a fixed order and the theme colors
  - test: web/src/features/agents/capacity-options.test.ts::leaves out empty states, so one state alone is a full ring
  - test: web/src/features/agents/capacity-options.test.ts::separates slices with a gap in the surface color and draws its tooltip inside the chart
  - test: web/src/features/agents/agents-page.test.tsx::draws one state as a full ring and names the chosen pool
  - test: web/src/features/agents/agents-page.test.tsx::says when there are no agents, without a donut
  - test: web/src/features/agents/agents-page.test.tsx::marks the capacity Live when the collector is ok
  - test: web/src/features/agents/agents-page.test.tsx::warns when the collector is %s and keeps showing the last data
  - test: web/src/features/agents/agents-page.test.tsx::is accessible with data
  - test: web/src/features/queue/queue-page.test.tsx::has no serious accessibility violations with data
  - test: tests/devenv/dev-stack-check.sh::test_all_agents_come_in_one_request
  - review: both pages were offered for review in the dev stack preview on the large mock scenario (3 pools, 200 agents); the user approved closing (2026-11-17)
  - gate: ./verify.sh full mode VERIFIED (2026-11-17)
- Notes: Approved 2026-11-17, from the Ref/UIRef screenshots ("Shift coverage" donut and filter chips with counts). Refined at start for the expected scale (about 20 pools of at least 20 agents): one all-agents endpoint instead of a request per pool, chips instead of pool cards, a paged table. Replaces the Queue page's pool dropdown from F-031. Built 2026-11-17: the donut counts each agent once (disabled, then offline, then busy, otherwise idle), because the per-pool counts overlap; offline red and busy teal are in the color-blind floor band in dark mode, so they never touch on the ring and the legend carries the numbers as text. The address is read through useLocation and useNavigate, because useSearchParams bundles an external polyfill address in an error message that the build check refuses. Mutation check: 9 of 9 caught after two tests were strengthened (paging reset with a filter that still spans pages; pool order by name, not id). Security review: no findings. Follow-up worth considering: the main bundle is over 500 kB (mostly ECharts); code-splitting the chart pages would shrink the first load.

## F-037: Overview with live platform flow and health checklist
- Status: planned
- Phase: 3
- Depends on: F-030, F-031, F-032, F-033, F-034
- Acceptance:
  - [ ] `GET /api/ops/overview?connectionId=` (Viewer; ETag and compression) returns, from data already collected: queued jobs and p95 wait (last hour), agents busy, idle, and offline, pipelines running, runs succeeded and failed in the last hour, each with its "as of" time, plus a list of health checks each with status ok, warning, or unknown and the measured value; field errors and 404 as the other Ops endpoints; tests for each value and the denied paths
  - [ ] Health checks with documented defaults (docs/ARCHITECTURE.md): every pool has an idle online agent; p95 wait in the last hour under 5 minutes; no failed runs in the last hour; every collector job ok. A check with no data is unknown, never ok
  - [ ] The Overview page (`/`) draws the flow Queue → Agents → Running → Results as connected stages with live counts, each stage colored and labeled by its health and linking to its page; dots move along the links at a rate that follows real activity (none when idle); plain SVG with CSS animation, no new package
  - [ ] Motion respects prefers-reduced-motion (no moving dots, counts still shown); the flow has a text label and a "Show as list" view with every stage's numbers; the health checklist shows each check with an icon and text (✓ ok, ⚠ warning, ? unknown), never color alone
  - [ ] KPI tiles: success rate (last 24 hours), p95 wait, agent usage (busy / online), and failed runs today, each with its "as of" time
  - [ ] States, each with a test: no connection, not collected yet, loading, error with retry, partial data (stages whose feature has no data show "Not collected yet"), data, and stale; axe-clean in both themes; the user reviews the page as the UI checkpoint
- Evidence:
- Notes: Approved 2026-11-17, from the Ref/UIRef screenshots ("Live Flow" system map with animated connectors, outcome checklist, and KPI bars). Adapted to the AdoPulse brand and to real collected data only, not copied. "System Layer" chips (Build & Release, Code, Work & Tests, Platform) are left for when F-040 to F-051 add those areas. Suggested order: F-036, F-035, F-032, F-033, F-034, then F-037.

## F-038: Filter agents by capacity state
- Status: planned
- Phase: 3
- Depends on: F-036
- Acceptance:
  - [ ] Choosing a state in the capacity legend (or its donut slice) filters the agent table to agents in that state, using the same state rule as the donut (disabled, then offline, then busy, otherwise idle); choosing it again clears it
  - [ ] It combines with the pool chip and the name filter, and is kept in the address (`?state=busy|idle|offline|disabled`); an unknown value is ignored
  - [ ] The legend rows are toggle buttons (aria-pressed); the table heading names the state, a clear button removes it, and an empty result says so ("No busy agents in this pool."); keyboard-usable and axe-clean in both themes
- Evidence:
- Notes: Suggested by the user while reviewing F-036 (2026-11-17) and kept as a later enhancement, after the main features.

# Phase 4 and later (refine at start)

## F-040: Work item statistics
- Status: planned
- Phase: 4
- Depends on: F-014
- Acceptance:
  - [ ] Work item counts come from WIQL and work item reads (Analytics OData is not used: on Server 2022 it needs the Analytics extension), behind an interface so an OData source can be added later as its own feature
  - [ ] A work items collector job (`Collector:Jobs:WorkItems`, default every 15 minutes) keeps one row per work item (id, project, type, state, changed date; no titles, no people): a full scan on the first run and once a day (which also drops deleted and moved items), and between them only items changed since the last run; WIQL queries are split by created-date range so no result exceeds the 20,000 limit, and work items are read in batches of at most 200 ids; new tables by migration; profiles whose last probe found work items not available or not permitted are skipped
  - [ ] `GET /api/insights/work-items?connectionId=&collection=&project=` (Viewer; ETag and compression; field errors and 404 as the Ops endpoints) returns counts by type and by state per project with totals and freshness per collection
  - [ ] The Work items page (`/work-items`) for the connection chosen in the header: a project filter kept in the address (`?project=`), a grid of counts by type and state with totals, and a stacked bar per type built with the existing ECharts wrapper, with a text label and a table view; theme colors checked for color-blind separation and contrast in both themes
  - [ ] States, each with a test: no connection, not collected yet, loading, error with retry, no work items, data, and stale; axe-clean in both themes
  - [ ] With the dev stack and the mock connection added, the endpoint through the dev proxy reports the mock's work item types within 3 minutes, checked by tests/devenv/dev-stack-check.sh; the user reviews the page as the UI checkpoint
- Evidence:
- Notes: Criteria refined and approved 2026-11-17 (parallel track with F-032, built after F-014).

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
  - [ ] Refine at start: api-version 7.1 and later beside the 7.0 baseline, chosen per connection (ideally detected by the capability probe), each version built from its own Microsoft Learn reference with its own fixtures and mock routes; PAT and Entra ID auth; capability differences
- Evidence:
- Notes: Approach agreed 2026-11-17: the app keeps its own models (pools, agents, job requests) and the collector maps into them; AdoPulse.AzureDevOps gets one adapter per api-version, each from its own Microsoft Learn reference; the capability probe negotiates the newest version a connection allows and falls back on the server's version-out-of-range error; tolerant parsing keeps older adapters working against newer servers. Built when the second version arrives, not before.

## F-063: PostgreSQL provider
- Status: planned
- Phase: 6
- Acceptance:
  - [ ] Refine at start
- Evidence:

## F-065: SQL Server provider
- Status: deferred
- Phase: 6
- Acceptance:
  - [ ] Refine at start: resolve the licensing question in docs/adr/0005-sqlite-only-for-now.md first (legal approval for Microsoft.Data.SqlClient.SNI.runtime and Microsoft.Identity.Client.NativeInterop, or exclude the broker and prove connections against a real SQL Server); then add SqlServerAdoPulseDbContext with its own migration set, a model check, and tests against a SQL Server container
- Evidence:
- Notes: Deferred from F-022 on 2026-11-14 (user decision, option C).

## F-064: Packaging for IIS, container, and reverse proxy
- Status: planned
- Phase: 6
- Acceptance:
  - [ ] Refine at start: self-contained publish, IIS web.config, Docker images, nginx and Apache examples, install guide
  - [ ] On a Windows host without DataProtection:CertificatePath, Data Protection keys are encrypted with DPAPI (moved from F-020), stay readable across restarts under the IIS app-pool identity, and the install guide says what happens when that identity changes
- Evidence:
