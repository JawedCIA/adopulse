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

- Development runs natively on Windows 11 (.NET 10 SDK, Node LTS, Docker Desktop). Run `./verify.sh` from Git Bash. Docker images and CI still target Linux, so keep paths, line endings (LF, see .gitattributes), and file-name casing portable.
- Brand assets (logos, icons, favicons, color tokens) live in `assets/brand/`; see its BRAND.md before any UI or branding work.
- There is no real Azure DevOps Server in this environment. Everything talks to the mock in `src/AdoPulse.MockAdo`. Never point code, tests, or scripts at a real ADO URL.
- The app will later be deployed inside an air-gapped network. Assume no internet at runtime: no CDNs, no external fonts, no telemetry, no calls home.

## When you are unsure

Ask. A short question is cheaper than a wrong assumption about an ADO response shape, a security rule, or what "done" means for a feature.
