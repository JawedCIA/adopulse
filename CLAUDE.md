# CLAUDE.md

This file is loaded at the start of every Claude Code session. The shared rules for any AI agent working in this repo live in AGENTS.md and are imported here:

@AGENTS.md

## Claude Code specifics

- Start every feature with `/feature-start F-xxx`. Finish it with `/feature-done F-xxx`. Do not skip either.
- Use plan mode for anything that touches more than one project or adds a new endpoint. Show the plan, wait for approval, then build.
- Run `./verify.sh --quick` after each meaningful change and `./verify.sh` before saying anything is done.
- Read the docs below only when the task needs them. Keep the context lean.

| When you are working on | Read first |
|---|---|
| Anything structural, new project, hosting, data flow | docs/ARCHITECTURE.md |
| Auth, secrets, outbound calls, input handling, headers | docs/SECURITY.md |
| The fake Azure DevOps server or ADO DTOs | docs/MOCK-ADO.md |
| Code style, naming, tests, UI patterns | docs/CONVENTIONS.md |
| Why a decision was made | docs/adr/ |

## Environment

- The host is Windows 11 with Docker Desktop and Git Bash; it is for editing only. Build, test, and run the gate in the dev container (F-004), which pins the .NET SDK, Node, and gitleaks: `docker compose -f compose.dev.yaml run --rm dev ./verify.sh`. Don't install or call `dotnet`/`npm` on the host. Use `bash` inside the container for anything else, e.g. `docker compose -f compose.dev.yaml run --rm dev dotnet test`.
- The container is Linux, so keep paths, line endings (LF, see .gitattributes), and file-name casing portable. .NET build output goes to a named volume, not `bin/`/`obj/` in the working tree. An empty `web/node_modules` folder on the host is the volume's mount point.
- `tests/devenv/smoke.sh` (run on the host) checks the dev container itself. Run it after changing `deploy/dev/Dockerfile` or `compose.dev.yaml`.
- Brand assets (logos, icons, favicons, color tokens) live in `assets/brand/`; see its BRAND.md before any UI or branding work.
- There is no real Azure DevOps Server in this environment. Everything talks to the mock in `src/AdoPulse.MockAdo`. Never point code, tests, or scripts at a real ADO URL.
- The app will later be deployed inside an air-gapped network. Assume no internet at runtime: no CDNs, no external fonts, no telemetry, no calls home.

## When you are unsure

Ask. A short question is cheaper than a wrong assumption about an ADO response shape, a security rule, or what "done" means for a feature.
