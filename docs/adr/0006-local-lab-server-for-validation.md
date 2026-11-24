# ADR 0006: A local lab server for validation

- Status: accepted
- Date: 2026-11-24
- Amends: ADR 0002 (mock-first development)

## Context

ADR 0002 builds AdoPulse against a mock made from Microsoft's published REST references, and leaves real-server differences to a later validation sprint. The mock can only be as right as the documentation: some operations are undocumented (listing project collections, F-029), some documented shapes differ from samples, and authentication, permissions, and IIS hosting can only be proven on a real Azure DevOps Server. The user can install Azure DevOps Server 2022 Express locally and wants AdoPulse validated against it, by hand and automatically.

## Decision

Allow one kind of real Azure DevOps Server: a **local lab**, installed by the user on their own machine, disposable, holding only synthetic data made by AdoPulse's seeding tool (F-073).

- **Manual validation:** the user runs AdoPulse against the lab and walks through a checklist of every page.
- **Automated validation (opt-in):** `./verify.sh --lab` runs the contract tests and the end-to-end checks against the lab, comparing its responses with the fixtures transcribed from Microsoft Learn. The lab's address comes from configuration and its PAT from an environment variable, never from a file in the repository.
- **Unchanged:** the normal gate (`./verify.sh`, `--quick`) and every test in `tests/` stay mock-only and need no lab. Nothing may target any Azure DevOps other than the configured lab host. Lab secrets are never logged or committed (the gate's gitleaks scans cover the working tree and history). Real organisations' servers stay out of bounds.

## Consequences

- Differences between the mock and a real server become findable: each one is either a mock fix (with its fixture) or an open question in docs/MOCK-ADO.md.
- F-029 can be built from a response captured from the lab.
- The lab needs the user's machine to run it (Windows, SQL Server Express, IIS), and a self-hosted agent registered to it so pipelines run.
- The lab suite is skipped when no lab is configured, so it never blocks work.

## Alternatives

- **Mock only (ADR 0002 as it was):** cheaper, but leaves every real-server difference to the target network, where finding them is slowest.
- **Validate only by hand:** misses what a checklist overlooks; the user asked for automation too.
