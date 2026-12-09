# Conventions

The goal is code that a new contributor can read once and follow. When in doubt, choose the boring, obvious option.

## General

- Names say what things are. No abbreviations except well-known ones (`Ado`, `Id`, `Url`).
- Small functions with one job. If a comment explains *what* a block does, extract it into a named function instead. Comments explain *why*.
- Handle the edge cases in the code, not in a comment: nulls, empty lists, timeouts, cancellation, partial failures.
- No dead code, no commented-out code.
- Commit messages: `type(F-xxx): summary`, where type is feat, fix, test, docs, refactor, chore.

## Backend (.NET 10, C#)

### Project setup

- `Directory.Build.props`: `net10.0`, `Nullable=enable`, `ImplicitUsings=enable`, `TreatWarningsAsErrors=true`, `AnalysisLevel=latest-recommended`, `Deterministic=true`, `RestorePackagesWithLockFile=true`.
- `Directory.Packages.props`: central package versions. No version numbers in individual project files.
- `.editorconfig` is the style authority; `dotnet format` enforces it.

### Code style

- File-scoped namespaces. One public type per file.
- Private fields are `_camelCase`; constants are `PascalCase` at any accessibility (.editorconfig).
- Classes are `sealed` unless designed for inheritance.
- DTOs and value objects are `record` types with `init` properties or positional parameters.
- `async` all the way, with a `CancellationToken` parameter on every async method that does I/O. Pass it down; never `CancellationToken.None` in app code.
- Time comes from `TimeProvider`, injected. Never `DateTime.Now` or `DateTime.UtcNow` directly.
- Use `DateTimeOffset` for timestamps.
- Logging through `ILogger<T>` with source-generated `[LoggerMessage]` methods. Structured properties, no string interpolation in log messages, no secrets.
- Configuration through options classes with validation and `ValidateOnStart()`.
- Database changes: change the entities or `AdoPulseDbContext`, then add a migration for every supported provider (today only SQLite, ADR 0005) in the dev container (`dotnet tool restore` first; the tool is pinned in `.config/dotnet-tools.json`):
  `dotnet tool run dotnet-ef migrations add <Name> --project src/AdoPulse.Data --startup-project src/AdoPulse.Data --context SqliteAdoPulseDbContext --output-dir Migrations/Sqlite --namespace AdoPulse.Data.Migrations.Sqlite`. On the first migration of a new provider, check that the model snapshot landed in the output folder (dotnet ef may place it in a namespace-derived folder). Migration files are generated code (`.editorconfig`); never hand-edit them except to fix a generated mistake. Times are `DateTimeOffset` in UTC.
- Expected failures (not found, ADO unavailable, validation) are results, not exceptions. Exceptions are for bugs and truly unexpected states.
- HTTP calls only through typed clients registered with `IHttpClientFactory` and the standard resilience handler.

### API design

- Minimal APIs grouped by feature: `app.MapGroup("/api/agents").MapAgentEndpoints()`.
- Every endpoint: explicit `RequireAuthorization(AppPolicies.Viewer | Operator | Admin)`, typed results (`Results<Ok<T>, NotFound, ProblemHttpResult>`), and OpenAPI metadata: `.WithSummary(...)` always, and `.ProducesProblem(...)` for each status a `ProblemHttpResult` can carry (404, 409, 429). Endpoints that change state also call `.RequireAntiforgeryHeader()`. A test enumerates every endpoint and enforces both.
- Integration tests sign users in with the test-only `TestSignInHandler` (headers `X-Test-User`, `X-Test-Groups`) through `ApiFactory.CreateClientAs(...)`; never add a test-only path to production code.
- Routes are lowercase, plural nouns: `/api/pools/{poolId}/agents`.
- Lists are paged with `limit` (max enforced) and a cursor; never return unbounded lists.
- Errors are ProblemDetails.

### Tests

- xUnit v3. Test names read as sentences: `Returns_401_when_pat_is_missing` (CA1707 is off for `tests/` only, in `tests/.editorconfig`).
- Test packages come from `tests/Directory.Build.props`; test projects don't add their own. We use `xunit.v3.mtp-off` with `xunit.runner.visualstudio` (VSTest), not the default `xunit.v3`, because the default pulls in Microsoft.Testing.Platform's telemetry extension and Application Insights.
- Repository rules (solution layout, build settings, packages, project dependencies) live in `tests/AdoPulse.Architecture.Tests`.
- Arrange, Act, Assert with blank lines between, no comments needed.
- Assertions with plain xUnit `Assert` or Shouldly. Do not use FluentAssertions 8 or later (commercial license).
- Integration tests use `WebApplicationFactory` against the mock ADO host and are marked `[Trait("Category", "Integration")]` so quick mode can skip them.
- No sleeping in tests. Use the fake `TimeProvider` and the mock's `/_mock/advance`.
- Collector time budgets and the run limit come from the injected `TimeProvider` (`GetTimestamp`, `new CancellationTokenSource(limit, time)`). In the Collector tests `TestClock.Elapse` is the only way elapsed time moves, and timers made through the clock fire on it, so a busy machine cannot change a result (F-099). Wait for background work on a signal from it, not by polling real time.
- When tests fail, `./verify.sh` prints each failing test's name, message, and first stack lines, and keeps the whole run in `artifacts/verify/<step>.log` (gitignored) for diagnosis afterwards (F-099).
- Test the failure paths: 401, 403, 404, 429, timeouts, empty data, malformed data.

## Frontend (React, TypeScript)

### Setup

- TypeScript `strict: true`, plus `noUncheckedIndexedAccess` and `exactOptionalPropertyTypes`.
- npm scripts that verify.sh expects: `lint`, `typecheck`, `test` (runs `vitest run`), `build`.
- ESLint flat config with typescript-eslint, react-hooks, jsx-a11y. Prettier for formatting.
- Path alias `@/` for `src/`.
- Exact versions only (`web/.npmrc`); install scripts are disabled.
- Tests read project files through `src/test/paths.ts` (`webPath`, `repoPath`), never `new URL(..., import.meta.url)`, which jsdom and Vite don't treat as a file path.

### Theme and brand

- Colors come from tokens: brand tokens in `src/app/brand-tokens.css` (a byte-identical copy of `assets/brand/brand-tokens.css`) and app tokens in `src/app/tokens.css`. Tailwind classes use their names (`bg-surface`, `text-muted-foreground`, `border-control-border`, `ring`). No raw hex values in components.
- A new text or control color pair goes into `contrast.test.ts`, which enforces WCAG AA in both themes. Translucent colors (glass) are composited over the layers beneath them before measuring.
- Design system (F-005, premium dark glass): cards, panels, and states sit in `GlassCard` (`src/components/ui/glass-card.tsx`, styles in `theme.css`). Use the tokens, never one-off values: `bg-glass`, `border-glass-border`, `bg-sidebar`, `rounded-card`, and the status colors `text-success`, `text-indigo` (secondary series), `text-warning`, `text-failure` for charts and status indicators. Status is never shown by color alone.
- Motion uses `--app-duration-fast` (150 ms) and `--app-duration` (200 ms); nothing slower. `prefers-reduced-motion` switches all of it off.
- Ambient light (`AmbientLight`) is decorative: `aria-hidden`, `pointer-events-none`, behind the content.
- `public/theme-init.js` sets `data-theme` before first paint; it is an external script because the CSP forbids inline ones. Dark styles key off `[data-theme='dark']` only.
- Brand files in `public/` are copies of `assets/brand/`; `brand-assets.test.ts` fails if they drift. Update the original, then copy.

### Structure and patterns

- Feature folders under `src/features/<name>/` holding components, hooks, API calls, and tests together.
- Server state only through TanStack Query hooks (`useAgents`, `usePipelineRuns`). No fetching in components or effects.
- All API calls go through `src/lib/api-client.ts` (`apiRequest`): it sends `X-AdoPulse-Request: 1` on changes, validates responses with zod, and turns ProblemDetails into `ApiError` with `fieldErrors` for forms.
- Component tests fake the API with MSW (`src/test/msw.ts`); unhandled requests fail the test (`onUnhandledFrame: 'error'`, msw 3).
- Local UI state with `useState`/`useReducer`. No global state library unless an ADR says so.
- API types come from the generated OpenAPI types; responses are parsed with zod schemas at the boundary. After changing an endpoint, build the API (it rewrites `src/AdoPulse.Api/openapi/v1.json`), run `npm --prefix web run generate:api`, and commit both files. Add each new zod schema to `web/src/lib/api-contract.ts`.
- Function components only. Props typed with a `type`, not `interface`, unless extending.
- Charts go through a small wrapper in `src/lib/charts/` that imports only the ECharts modules used and applies the theme. Components never import `echarts` directly. Series colors come from the `--app-chart-1`, `--app-chart-2` tokens (stepped per theme and checked for color-blind separation and contrast against the surface); a second series also differs by more than color (dashed). Every chart has a text label and a table view with the same numbers. Tooltips use `renderMode: 'richText'`, because the CSP allows no inline styles in injected HTML.
- Status is always an icon plus a word, never color alone. Live states move (F-032): a spinning loader for running work (`motion-safe:animate-spin`), a pulsing dot (`animate-ping`) for live counts, a pulsing warning (`motion-safe:animate-pulse`) for stuck or failing things. Problem states tint their card or row (`bg-warning/15` stuck, `bg-warning/[0.07]` over typical). Changes draw the eye once, never continuously: `useArrivals` (`src/lib/use-arrivals.ts`) finds what is new since the last refresh (nothing on first load), and the `app-arrive`, `app-alert`, and `app-fade-out` classes in `theme.css` pulse once. All motion stops under `prefers-reduced-motion`.
- Browser storage only via `src/lib/preferences.ts`, and only for UI preferences.

### Every data widget handles five states

1. Loading: skeleton matching the final layout, no spinners that shift content.
2. Empty: a short sentence saying what would appear here and why it might be empty.
3. Error: what failed in plain language and a retry action.
4. Stale: data older than its freshness threshold shows "as of" time with a warning style. Ops pages show it with `FreshnessNote` (or `UpdatedAgo` for one item) from `src/features/ops/freshness.tsx` (F-034): "Updated 12 s ago", ticking, warning when the collector is late or failing. Tests that look for page text the header can also show ("Not collected yet", "Live") search within `main`.
5. Data: the real thing.

A component test covers each of these states.

### UI and UX

- Clean and calm. The dashboard should be readable on a wall screen and on a laptop.
- Status is never shown by color alone: pair color with an icon and text (accessibility, and it works in grayscale).
- Light and dark themes from the OS setting, with a manual toggle. Charts follow the theme.
- Numbers and dates through `Intl` formatters; relative time for recent events ("3 min ago") with the exact time on hover.
- Keyboard navigable, visible focus, semantic HTML, labels on every control. Respect `prefers-reduced-motion`.
- Tables: sortable, filterable, virtualized past a few hundred rows, sticky headers.
- Sorting (F-080): every orderable column heading is a `SortHeader`, and the sort lives in the address as `?sort.<table>=<column>:<asc|desc>` through `useTableSort` (hand-written tables, with `sortRows`) or `useTableSorting` (TanStack Table). Clicks go ascending, descending, then back to the table's own order. A table loaded a page at a time from the server (Failures' runs) does not sort in the browser and says its order instead.
- Deep links: filters and selected ranges live in the URL so a view can be shared.

### Collection filter (F-077)

- A page whose data is per collection puts `<CollectionFilter filter={useCollectionFilter()} />` in its `PageHeader` `actions`; its hooks take the choice as a trailing `collection` argument ('' for every collection), sent as `collection=` and appended to the query key (so the live refresh, which matches key prefixes, still finds it).
- Data that belongs to the server, not a collection, has no filter: agent pools, their agents, and their queue (F-081), so the Agents and Queue pages have none, and their endpoints take no `collection`.
- The choice belongs to its page and its address (`?collection=`); it is never shared between pages. The Overview has no filter: it is the whole-server view.
- Pass `resets` with the address values that belong to one collection (project, definition, repository), so a new collection starts without them. A page that needs exactly one collection (Access) uses `allowAll={false}`.
- Tables whose rows carry a collection add a `collection` column and hide it with `useShowCollectionColumn()`; the empty state before the first collection is `NotCollected`, which names the chosen collection.

### Help tips (F-071)

- Explain a figure, chart, or check whose meaning is not obvious with `HelpTip` (`src/components/help-tip.tsx`) beside its title: an "i" button named "About <name>" that opens on hover, focus, and tap.
- Words go in `src/features/help/help-text.ts`, in plain language and true to how the figure is calculated; change them there when the calculation changes.
- Put a tip beside a link, never inside one (a button inside a link is invalid HTML).
- A closed tip stays in the page so screen readers can read it as the button's description, so its words are in `textContent`; tests that compare an element's whole text use `visibleText` from `src/test/visible-text.ts`.

### Sidebar count badges (F-035)

An area can show a count beside its sidebar item, for something that needs attention now. To add one:

- Take the number from a query the app already makes for the chosen connection (`useBadges` in `src/app/sidebar.tsx`); never add an endpoint just for a badge.
- Add it with the area's path, the count, and the words that finish the link's name, such as `add('/agents', offline, 'offline')`: the link then reads "Agents, 3 offline" to screen readers, and the badge itself is hidden from them.
- A badge is left out at zero and while its data is loading, failed, or not collected yet; it reads "99+" above 99.
- Count what needs attention (offline agents, queued jobs, failed runs in the last hour, open alerts), not totals.
- Test the count, the link's name, and each case that hides it.

### Tests

- Vitest with Testing Library. Query by role and label, as a user would.
- MSW mocks the dashboard API in component tests.
- Each widget: one test per state from the list above, plus interaction tests for filters and sorting.
- An axe accessibility check on each page.
