# AdoPulse

A self-hosted analytics and monitoring dashboard for Azure DevOps Server 2022, with Azure DevOps Services support planned. Agent health across pools, queue wait times, running pipelines with stage progress, failures, work item and test statistics, usage, and platform health in one place.

Runs on IIS, in a container, or behind nginx/Apache. Works fully offline at runtime.

> Status: early development against a simulated Azure DevOps Server. See FEATURES.md for progress.

## Repository guide

| File | Purpose |
|---|---|
| AGENTS.md | Rules for anyone (human or AI) working here |
| CLAUDE.md | Claude Code entry point |
| FEATURES.md | Feature ledger: the source of truth for scope and status |
| verify.sh | The quality gate. Nothing is done until it passes |
| docs/ARCHITECTURE.md | How the system fits together |
| docs/SECURITY.md | Threat model and security controls |
| docs/MOCK-ADO.md | The fake Azure DevOps Server and its simulation engine |
| docs/CONVENTIONS.md | Code style, testing, and UI patterns |
| docs/KICKOFF.md | How to start building with Claude Code |
| docs/adr/ | Architecture decisions |
| assets/brand/ | Logo, icons, favicons, color tokens (see assets/brand/BRAND.md) |

## Quick start

Available after F-003. Until then, see docs/KICKOFF.md.

## License

[MIT](LICENSE)
