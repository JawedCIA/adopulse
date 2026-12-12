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
  <img alt="The AdoPulse Overview in the dark theme: key figures with sparklines, the platform inventory, and live activity and results charts a minute at a time" src="docs/images/overview.webp" width="900">
  <br>
  <sub>The Overview, against the simulated Azure DevOps Server (multi scenario).</sub>
</p>

<p align="center">
  <img alt="Wall mode on a 1920 by 1080 screen: the headline status and clock, the Azure DevOps server band, the inventory ribbon, every agent by pool, key figures, the platform flow, deployments, and a ticker of failures and alerts" src="docs/images/wall.webp" width="900">
  <br>
  <sub>Wall mode, a live full-screen view for a TV in the team room.</sub>
</p>

---

> **Status:** in active development, before a first release. Every page below is built and tested against a simulated Azure DevOps Server, and AdoPulse has been installed on IIS against a real Azure DevOps Server 2022. Progress is tracked feature by feature in [FEATURES.md](FEATURES.md).

## Why AdoPulse

Azure DevOps Server shows you one pipeline, one pool, or one project at a time. Platform teams need the whole picture: which agents are down, how long jobs wait in the queue, which runs are stuck, and what failed overnight. AdoPulse collects that data from the Azure DevOps REST APIs and presents it on one live dashboard, inside your own network.

- **Self-hosted.** Your data stays on your infrastructure.
- **Air-gap ready.** No CDNs, external fonts, telemetry, or calls home. It works fully offline at runtime.
- **Read-only.** It needs only a read-only identity on Azure DevOps.
- **Built for Azure DevOps Server 2022**, with Azure DevOps Services support planned.

## Capabilities

Each page of the sidebar, and what it is for. Every figure says when its data was collected and warns when collection falls behind; every page that reads per collection can be filtered to one.

| Page | Purpose |
|---|---|
| **Operations** | |
| **Overview** | The state of the whole platform at a glance: success rate, queue wait, agent usage, and failures with sparklines; the platform inventory (collections, projects, agents, pipelines, repositories, work items, tests, pull requests, active users, deployments); live activity a minute at a time; and the platform flow from queue to results, with health checks that turn red |
| **Agents** | Agent health across every pool: online, offline, busy, idle, and disabled agents, capacity over time, load per agent, how long an agent has been offline, version drift, and each agent's operating system |
| **Queue** | Jobs waiting for an agent: queued and running jobs and the longest wait per pool now, and how long jobs wait (median and 95th percentile) over time |
| **Pipelines** | Pipeline runs in progress, with each stage's progress, elapsed time against the typical duration, and runs that are taking far too long |
| **Failures** | Runs that failed in the last 24 hours or 7 days, with the stage, job, and task that failed, the most failing pipelines and tasks, and a link to each run |
| **Alerts** | Alerts raised from the health of agents, queues, pipelines, deployments, and the collector: open, acknowledged, and resolved, and the alert rules |
| **Insights** | |
| **Work items** | Work item counts by state and by type, for all projects or one, through Analytics where it is installed |
| **Attachments** | Files attached to work items and test cases per day and by work item type, checked by their contents (not just their names) so a file whose name doesn't match its content is flagged |
| **Tests** | Test runs, failed tests, and pass rates across pipelines, a daily trend, pipelines worst first, and flaky tests where Analytics is available |
| **Pull requests** | Pull request health across repositories: open, waiting on reviewers, changes requested, merge conflicts, completed and abandoned, time to complete, open pull requests by age, and the oldest open |
| **Trends** | DORA metrics over the pipelines you mark as deployments (deployment frequency, change failure rate, time to restore) and pull request cycle time, with weekly trends of pipeline runs, success rate, deployments, and test pass rate |
| **Environments** | Deployments to each environment from Development to Production by tier, deployments per week, what is deploying or waiting now, and the flow of each pipeline through its environments |
| **Tasks** | Which pipelines use which tasks, and at which versions, from the tasks that really ran |
| **Usage** | Who uses Azure DevOps and how much: people active in the last 24 hours, 7 days, and 30 days, the busiest hour, active people per day, and activity by kind, counted from what people changed, not what they browsed |
| **Administration** | |
| **Platform** | The health of the Azure DevOps Server itself: availability, response times, errors and throttling per API area, and projects stuck being created or deleted |
| **Access** | Who can reach which project, and through which group: a project's groups, their members, and its teams, or one person's or group's access |
| **Settings** | Connections to Azure DevOps (tested before saving, tokens encrypted), what each collector job last collected, and when a project counts as active |
| **Wall mode** | A full-screen live view for a TV or a large monitor, opened from the Overview: the headline status, the Azure DevOps server band, every agent pool with its busy, idle, and offline agents (naming those offline), how many agents run each operating system, the server's response time over the last 24 hours, key figures, the platform flow, deployments, and a ticker; a red banner when something needs attention, and optional rotation through focus scenes (`/wall?rotate=30`) |

## Tour

A picture of every page, taken against the simulated Azure DevOps Server (multi scenario). [docs/SCREENSHOTS.md](docs/SCREENSHOTS.md) says how they are taken.

### Operations

**Agents**: agent health across every pool.

<img alt="The Agents page: pools, agents, online, busy, offline, and disabled, a chip per pool, the capacity donut, and agents over time" src="docs/images/agents.webp" width="800">

**Queue**: jobs waiting for an agent.

<img alt="The Queue page: queued and running jobs and the longest wait per pool now, and the wait time percentiles over time" src="docs/images/queue.webp" width="800">

**Pipelines**: runs in progress.

<img alt="The Pipelines page: runs in progress with each stage's state and elapsed time against the typical duration" src="docs/images/pipelines.webp" width="800">

**Failures**: runs that failed recently.

<img alt="The Failures page: failed runs and failure rate in the last 24 hours, the most failing pipelines and tasks, and each failed run with where it failed" src="docs/images/failures.webp" width="800">

**Alerts**: alerts from the health of the platform.

<img alt="The Alerts page: open and resolved alerts with their kind and when they opened, each open one with an Acknowledge button" src="docs/images/alerts.webp" width="800">

### Insights

**Work items**: counts by type and state.

<img alt="The Work items page: work item counts by state, and a chart of each type by state" src="docs/images/work-items.webp" width="800">

**Attachments**: files attached to work items and test cases.

<img alt="The Attachments page: files attached in the last 7 days, their size, files whose name does not match their content, files per day, and files by work item type" src="docs/images/attachments.webp" width="800">

**Tests**: test results across pipelines.

<img alt="The Tests page: pass rate, test runs, failed and flaky tests, the pass rate by day, and pipelines worst first" src="docs/images/tests.webp" width="800">

**Pull requests**: pull request health across repositories.

<img alt="The Pull requests page: open pull requests, waiting on reviewers, changes requested, merge conflicts, completed, time to complete, and open pull requests by age" src="docs/images/pull-requests.webp" width="800">

**Trends**: DORA metrics and weekly trends.

<img alt="The Trends page: deployment frequency, change failure rate, time to restore, and pull request cycle time, with weekly charts of pipeline runs, success rate, deployments, and test pass rate" src="docs/images/trends.webp" width="800">

**Environments**: deployments from Development to Production.

<img alt="The Environments page: deployments to Development, Test, and Production with their success rate, deployments per week by tier, and what is deploying now" src="docs/images/environments.webp" width="800">

**Tasks**: which pipelines use which tasks.

<img alt="The Tasks page: every task with how many pipelines use it, the versions in use, and when it was last seen" src="docs/images/tasks.webp" width="800">

**Usage**: who uses Azure DevOps, and how much.

<img alt="The Usage page: people active in the last 24 hours, 7 days, and 30 days, the busiest hour, active people per day, and activity by kind" src="docs/images/usage.webp" width="800">

### Administration

**Platform**: the health of the Azure DevOps Server itself.

<img alt="The Platform page: availability, response time, error rate, and throttling of the Azure DevOps Server, response time over 24 hours, and requests by API area" src="docs/images/platform.webp" width="800">

**Access**: who can reach which project.

<img alt="The Access page for one project: its groups with their access level and members (people and AD groups), and its team" src="docs/images/access.webp" width="800">

**Settings**: connections to Azure DevOps.

<img alt="The Settings page: the connection to the simulated Azure DevOps Server, its available areas, and when each collector job last collected" src="docs/images/settings.webp" width="800">

### Wall mode

The main screen is shown above. With rotation on, the wall moves through focus scenes: the agent fleet, pipelines, deployments, and the platform (the server's response time over the last 24 hours and its slowest areas).

<img alt="The wall's pipelines scene: runs in progress with their stages, and the latest failures, under the headline and clock" src="docs/images/wall-scene.webp" width="800">

## Deployment

Available today:

| Option | Notes |
|---|---|
| **IIS** | Self-contained package with web.config and Windows Integrated authentication; download it from the repository's Releases page or a run of the **Package** workflow (Actions), with a `.sha256` to check it with `Get-FileHash`; see [docs/INSTALL-IIS.md](docs/INSTALL-IIS.md#downloading-the-package) |
| **Docker and Docker Compose** | Images for amd64 and arm64 on `ghcr.io/jawedcia/adopulse`, published with each release from the first one after v0.4.0: non-root, read-only filesystem, a `docker compose` setup with HTTPS, a `docker save` archive for networks without internet, and a demo against the simulated Azure DevOps Server; see [docs/INSTALL-DOCKER.md](docs/INSTALL-DOCKER.md) |

Planned, not available yet:

| Option | Notes |
|---|---|
| **Reverse proxy** | Behind nginx or Apache on Linux (F-100) |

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

## How it fits together

The web dashboard calls the API; the collector reads Azure DevOps (or the simulated server) on a schedule and stores what it reads in the database, which the API's queries, alerts, and live updates read. Details are in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

<a href="docs/images/architecture-diagram.webp"><img alt="AdoPulse architecture: the web dashboard calls the API services; the collector and Azure DevOps client read Azure DevOps or the simulated server and write to the database, which the API reads" src="docs/images/architecture-diagram.webp" width="600"></a>

## Technology

| Layer | Stack |
|---|---|
| Backend | .NET 10 (LTS), ASP.NET Core minimal APIs, EF Core, SignalR |
| Frontend | React 19, TypeScript, Vite, Tailwind CSS, TanStack Query, Apache ECharts |
| Testing | xUnit, WebApplicationFactory, Vitest, Testing Library, and a simulated Azure DevOps Server |

## Roadmap

Built: the mock Azure DevOps Server, the core platform (connections, collector, storage, API, sign-in, live updates), every page above, alerting, wall mode, the IIS package, and Docker images with Docker Compose. Planned next:

| Area | Scope |
|---|---|
| Connections | Azure DevOps Services support, finding collections automatically, limiting which hosts a connection may reach |
| Sign-in | A Users page for local accounts, and display accounts so a wall stays signed in |
| Wall mode | Choosing which parts the wall shows |
| Hosting | Reverse proxies (nginx, Apache), and the collector as a service |
| Data | PostgreSQL; SQL Server after a licensing review |
| Validation | A local lab Azure DevOps Server with seeded data |

The detailed acceptance criteria are in [FEATURES.md](FEATURES.md).

## Getting started

**Try the demo with Docker** (from the first release after v0.4.0). It runs AdoPulse against a simulated Azure DevOps Server, with nothing to prepare:

```bash
curl -fsSLO https://raw.githubusercontent.com/JawedCIA/adopulse/main/compose.demo.yaml
docker compose -f compose.demo.yaml up -d
docker compose -f compose.demo.yaml logs demo-admin   # the demo Admin's one-time password
```

Then open http://localhost:8080 and sign in as `demo-admin`. To install it for real with Docker Compose, follow [docs/INSTALL-DOCKER.md](docs/INSTALL-DOCKER.md).

**On Windows Server with IIS:** download the package from the [Releases](https://github.com/JawedCIA/adopulse/releases) page and follow [docs/INSTALL-IIS.md](docs/INSTALL-IIS.md).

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
