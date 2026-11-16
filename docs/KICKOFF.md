# Kickoff: building AdoPulse with Claude Code

This is the step-by-step guide for starting development. Follow the sessions in order. Each session is one feature, one branch, one commit (or a few small ones).

## 1. One-time setup

The host needs only **Docker** (Docker Desktop on Windows) and **git**. The .NET SDK, Node, and gitleaks come pinned in the dev container (`deploy/dev/Dockerfile`, F-004); don't install them on the host.

```bash
git clone https://github.com/JawedCIA/adopulse.git && cd adopulse

# First run builds the image (needs internet once); later runs reuse it and its caches.
docker compose -f compose.dev.yaml run --rm dev ./verify.sh

# Interactive shell with dotnet, node, npm, gitleaks
docker compose -f compose.dev.yaml run --rm dev

# Check the dev container itself (run on the host, e.g. Git Bash)
tests/devenv/smoke.sh

# Install web dependencies, then run the web app at http://localhost:5173
docker compose -f compose.dev.yaml run --rm dev npm --prefix web ci
docker compose -f compose.dev.yaml run --rm --service-ports dev npm --prefix web run dev

# The whole local stack: mock Azure DevOps (5080), API (5100, signed in as the Development Admin),
# and the web app at http://localhost:5173 with /api proxied to the API. It prints a throwaway PAT
# for adding the mock under Settings > Add connection. Check it end to end with dev-stack-check.sh.
# Add --local-accounts to both to use sign-in with a form instead: a new Admin and a random
# password are created and printed (F-027).
docker compose -f compose.dev.yaml run --rm --service-ports dev ./scripts/dev-stack.sh
docker compose -f compose.dev.yaml run --rm -T dev bash tests/devenv/dev-stack-check.sh

# The dev stack collects in the API process (Collector:Mode=InProcess). To try the standalone worker:
# run the API with Collector__Mode=Disabled and, next to it, `dotnet run --project src/AdoPulse.Api -- collector`
# with Collector__Mode=Standalone and the same database and DataProtection settings.
```

Tip: `alias dev='docker compose -f compose.dev.yaml run --rm dev'` turns these into `dev ./verify.sh` and `dev dotnet test`.

Build output and `web/node_modules` live in named volumes, not in your working tree. To start from scratch, run `docker compose -f compose.dev.yaml down -v`. For the air-gapped network, build the image once outside, then move it in with `docker save adopulse-dev:local` and `docker load`.

The exec bit on verify.sh is stored in git (`git update-index --chmod=+x verify.sh`), so it stays executable on Linux checkouts and in containers.

Optional but useful: download the 7.0 spec files for `build`, `distributedTask`, `core`, `wit`, `test`, `git`, and `hooks` from the `MicrosoftDocs/vsts-rest-api-specs` repository into `specs/` (gitignored). Claude Code can then read the exact definitions instead of relying on memory.

## 2. How each session works

```
git switch -c feat/F-001-solution-skeleton
claude
> /feature-start F-001
  ... review criteria and plan, approve ...
  ... Claude builds, runs ./verify.sh --quick along the way ...
> /feature-done F-001
  ... review summary ...
git add -A && git commit -m "feat(F-001): solution skeleton and build gate"
git switch main && git merge --ff-only feat/F-001-solution-skeleton
```

Habits that keep quality high:

- **Read the plan before approving.** That's where wrong assumptions are cheapest to fix.
- **Run `./verify.sh` yourself** before merging. Trust the gate, not the summary.
- **Start a fresh session per feature** (`/clear` or a new `claude`). Long sessions drift.
- **Push back on vague criteria.** If Claude proposes "works correctly", ask for the test.
- **Approve dependencies deliberately.** Every package has to come into the air-gapped network later.

## 3. Session order and starter prompts

Paste these after `/feature-start`. They add context the ledger can't hold.

### Session 1: F-001 backend skeleton

> Create the solution as described in AGENTS.md and docs/ARCHITECTURE.md. Use a .slnx solution if the .NET 10 SDK supports it, otherwise .sln. Add an architecture test that enforces the project dependency rules in ARCHITECTURE.md, including that MockAdo references nothing in src. Keep each project minimal: no placeholder classes beyond what the tests need.

### Session 2: F-002 frontend skeleton

> Set up web/ per docs/CONVENTIONS.md. Before installing anything, list every package with version and license for my approval. Keep it lean: React, React Router, TanStack Query, Tailwind, the shadcn/ui pieces we need for the shell, lucide icons, zod, and the test stack. ECharts and TanStack Table can wait until the first feature that uses them. The shell should look finished even when empty: sidebar, header, theme toggle, and a calm empty state on each page.

### Session 3: F-010 mock host conventions

> Build the AdoPulse.MockAdo host with only the cross-cutting behavior from docs/MOCK-ADO.md: collection routing, api-version handling, list envelope, continuation tokens, PAT auth, JSON conventions, and ADO-style errors. Add one trivial route (projects returning an empty list) to prove the plumbing. Record anything the docs don't settle under Open questions.

### Session 4: F-011 simulation engine

> Build the engine with TimeProvider and a seeded random source as described in docs/MOCK-ADO.md. Focus on determinism and thread safety; prove both with tests (same seed equals same state; concurrent reads during ticks never see partial state). Scenarios load from JSON with validation errors that name the field.

### Sessions 5 to 8: F-012 to F-015

> Use /mock-endpoint for each route. Spec first, fixture and contract test second, code third.

### Session 9: F-003 local environment

> Now that the mock exists, add docker compose for mock-ado, database, api, and web as in the F-003 criteria. Non-root containers, health checks, depends_on with conditions.

### Then Phase 2 and the Ops board

Continue with F-020 through F-026, then F-030 through F-034. By the end of F-034 you have a working live Ops board against the simulated server, which is the right moment to schedule the validation sprint inside the real network.

## 4. Validation sprint (inside the real network)

1. Import the built artifacts and the dependency list through your normal approval path.
2. Configure a profile pointing at the real Azure DevOps Server with a read-only identity.
3. Record a handful of real responses per endpoint, sanitize them with the provided script, and run the contract tests against them.
4. Fix the differences in the mock and the client, resolve the Open questions in docs/MOCK-ADO.md, and mark them done.

## 5. If you already have an AI kit template

If your own AGENTS.md, FEATURES.md, or verify.sh template differs from these, put your versions next to these and ask Claude Code to merge them, keeping the stricter rule wherever the two disagree.
