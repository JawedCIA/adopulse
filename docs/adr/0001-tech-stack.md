# ADR 0001: Technology stack

- Status: accepted
- Date: 2026-11-13

## Context

The dashboard must run on IIS, in containers, and behind nginx/Apache on Windows and Linux. It must support Windows Integrated auth on-prem, work fully offline at runtime, feel fast, and be easy for others to install and extend. It should later support Azure DevOps Services.

## Decision

- Backend: ASP.NET Core on .NET 10 (LTS) with minimal APIs, EF Core, SignalR.
- Frontend: React with TypeScript and Vite, built to static files served by the backend.
- UI: Tailwind CSS with shadcn/ui components owned in the repo.
- Charts: Apache ECharts. Data fetching: TanStack Query. Tables: TanStack Table.
- Storage: SQL Server and SQLite first, PostgreSQL later, through EF Core providers. (Changed by ADR 0005: SQLite only until SQL Server passes a licensing review.)

## Consequences

- One deployable artifact runs in every hosting mode.
- Best available Kerberos/Negotiate support, which matters most for on-prem.
- Frontend packages must be imported into the air-gapped network; we keep the dependency list short.

## Alternatives considered

- Blazor: thinner chart and component ecosystem, heavier first load with WebAssembly.
- Next.js: needs a Node server for most of its value, awkward under IIS.
- Go or Node backend: portable, but Windows auth is harder and the team knows .NET.
- Grafana: fast to start, but limited drill-down and harder to ship as a product others install and configure.
