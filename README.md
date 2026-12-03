<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/brand/svg/adopulse-logo-dark.svg">
    <source media="(prefers-color-scheme: light)" srcset="assets/brand/svg/adopulse-logo-light.svg">
    <img alt="AdoPulse" src="assets/brand/svg/adopulse-logo-light.svg" width="420">
  </picture>
</p>

<p align="center">
  <strong>Self-hosted monitoring and analytics for Azure DevOps Server and Services.</strong><br>
  Agent health, queues, pipelines, failures, work items, and platform health in one place.
</p>

<p align="center">
  <a href="https://github.com/JawedCIA/adopulse/actions/workflows/ci.yml"><img alt="CI status" src="https://github.com/JawedCIA/adopulse/actions/workflows/ci.yml/badge.svg?branch=main"></a>
  <a href="https://github.com/JawedCIA/adopulse/actions/workflows/package.yml"><img alt="Package status" src="https://github.com/JawedCIA/adopulse/actions/workflows/package.yml/badge.svg"></a>
</p>

<p align="center">
  <a href="#capabilities">Capabilities</a> ·
  <a href="#deployment">Deployment</a> ·
  <a href="#security">Security</a> ·
  <a href="#roadmap">Roadmap</a> ·
  <a href="docs/ARCHITECTURE.md">Architecture</a> ·
  <a href="#license">License</a>
</p>

<p align="center">
  <img alt="The AdoPulse Overview in the dark theme: key figures with sparklines, the platform inventory (collections, projects, agents, pipelines, repositories, work items, tests, pull requests, active users, deployments) with a by-collection breakdown, live activity and results charts a minute at a time, and the platform flow from queue to results" src="docs/images/overview.png" width="900">
  <br>
  <sub>The Overview against the simulated Azure DevOps Server with two collections (multi scenario).</sub>
</p>

---

> **Status:** early development. AdoPulse is being built against a simulated Azure DevOps Server; nothing below is released yet. Progress is tracked feature by feature in [FEATURES.md](FEATURES.md).

## Why AdoPulse

Azure DevOps Server shows you one pipeline, one pool, or one project at a time. Platform teams need the whole picture: which agents are down, how long jobs wait in the queue, which runs are stuck, and what failed overnight. AdoPulse collects that data from the Azure DevOps REST APIs and presents it on one live dashboard, inside your own network.

- **Self-hosted.** Your data stays on your infrastructure.
- **Air-gap ready.** No CDNs, external fonts, telemetry, or calls home. It works fully offline at runtime.
- **Read-only.** It needs only a read-only identity on Azure DevOps.
- **Built for Azure DevOps Server 2022**, with Azure DevOps Services support planned.

## Capabilities

All of these are planned and not yet available. The roadmap below shows when each one is due.

| Area | What you get |
|---|---|
| **Agents and pools** | Online, offline, busy, idle, and disabled agents per pool; current job; time offline; version drift |
| **Queue** | Live queue depth per pool, with wait-time percentiles (p50, p95) over time |
| **Running pipelines** | Each run's stage progress, elapsed time against typical duration, and stuck runs flagged |
| **Failures** | Failed runs in the last 24 hours and 7 days, with the failing stage and task and a link to the run |
| **Work items and tests** | Counts by type and state, recently attached items, test pass rate, flaky tests |
| **Usage and platform** | Active users, server platform health, trends, DORA metrics, alerting |
| **Data freshness** | Every widget shows when its data was collected and warns when collection falls behind |

## Deployment

Runs on Windows or Linux in any of these ways:

| Option | Notes |
|---|---|
| **IIS** | Self-contained package with web.config and Windows Integrated authentication; download it from the repository's Releases page or a run of the **Package** workflow (Actions), with a `.sha256` to check it with `Get-FileHash`; see [docs/INSTALL-IIS.md](docs/INSTALL-IIS.md#downloading-the-package) |
| **Container** | Non-root Linux image with a read-only filesystem, configured through environment variables |
| **Reverse proxy** | Behind nginx or Apache |

The API serves the web app itself, so there is a single artifact to deploy. The collector runs in the same process by default, or as a standalone worker for larger installs.

**Databases:** SQLite, with SQL Server and PostgreSQL planned.

## Security

Security is designed in from the start ([docs/SECURITY.md](docs/SECURITY.md)):

- Secrets are encrypted at rest and never returned by any API
- Every endpoint requires authentication and an explicit role (Viewer, Operator, Admin)
- TLS validation is never disabled; internal certificate authorities are trusted through configuration
- Outbound calls go only to configured Azure DevOps hosts
- A strict Content Security Policy and security headers, with no inline scripts
- Every dependency is pinned, scanned, and license-checked

## Technology

| Layer | Stack |
|---|---|
| Backend | .NET 10 (LTS), ASP.NET Core minimal APIs, EF Core, SignalR |
| Frontend | React 19, TypeScript, Vite, Tailwind CSS, TanStack Query, Apache ECharts |
| Testing | xUnit, WebApplicationFactory, Vitest, Testing Library, and a simulated Azure DevOps Server |

## Roadmap

| Phase | Scope |
|---|---|
| 0 Foundation | Solution skeleton, app shell, local environment, containerized toolchain |
| 1 Mock Azure DevOps | Simulated server with realistic agents, builds, work items, and failure injection |
| 2 Core platform | Connection profiles, resilient ADO client, storage, collector, API, auth, live updates |
| 3 Ops board | Agents, queue, running and failed pipelines, data freshness |
| 4+ | Work items, tests, pull requests, usage, platform health, trends, alerting, packaging |

The detailed acceptance criteria are in [FEATURES.md](FEATURES.md).

## Getting started

A one-command local environment for running the product is coming in F-003.

To build from source, you need only Docker and git. The .NET SDK, Node, and gitleaks are pinned in a dev container:

```bash
git clone https://github.com/JawedCIA/adopulse.git && cd adopulse
docker compose -f compose.dev.yaml run --rm dev ./verify.sh
```

See [docs/KICKOFF.md](docs/KICKOFF.md) for the full contributor workflow.

## Contributing

Every change maps to a feature in [FEATURES.md](FEATURES.md) and must pass the quality gate:

```bash
docker compose -f compose.dev.yaml run --rm dev ./verify.sh
```

The CI workflow (`.github/workflows/ci.yml`) runs the same full gate in the same dev container on every push and on pull requests to main. Pull requests from forks wait for the maintainer's approval before they run.

Start with [AGENTS.md](AGENTS.md) for the working rules, then [docs/CONVENTIONS.md](docs/CONVENTIONS.md) for code style and testing.

<details>
<summary><strong>Repository guide</strong></summary>

| Path | Purpose |
|---|---|
| AGENTS.md | Rules for anyone (human or AI) working here |
| CLAUDE.md | Claude Code entry point |
| FEATURES.md | Feature ledger: the source of truth for scope and status |
| verify.sh | The quality gate. Nothing is done until it passes |
| docs/ARCHITECTURE.md | How the system fits together |
| docs/SECURITY.md | Threat model and security controls |
| docs/MOCK-ADO.md | The simulated Azure DevOps Server |
| docs/CONVENTIONS.md | Code style, testing, and UI patterns |
| docs/KICKOFF.md | How to start building with Claude Code |
| docs/adr/ | Architecture decisions |
| assets/brand/ | Logo, icons, favicons, and color tokens ([BRAND.md](assets/brand/BRAND.md)) |

</details>

## License

AdoPulse is released under the [MIT License](LICENSE).

<sub>Azure DevOps is a trademark of Microsoft Corporation. AdoPulse is an independent project and is not affiliated with or endorsed by Microsoft.</sub>
