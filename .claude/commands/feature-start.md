---
description: Start work on a feature from FEATURES.md
argument-hint: F-xxx
---

Start feature $ARGUMENTS.

1. Read the `$ARGUMENTS` entry in FEATURES.md. If it doesn't exist, stop and say so.
2. If another two features are already `in-progress`, stop and ask which one to finish first.
3. Read only the docs this feature needs (see the table in CLAUDE.md).
4. Check the acceptance criteria. Each one must be concrete and testable. If any is vague, says "refine at start", or misses an obvious edge case or security concern, propose a revised list and **wait for my approval** before continuing.
5. Once the criteria are approved, set the status to `in-progress`.
6. Write a short plan: files to add or change, tests to write first (mapped to each criterion), new dependencies needed (with name, version, license, reason), and any open questions. Wait for approval if the plan touches more than one project or adds a dependency.
7. Build in small steps: failing test, code, `./verify.sh --quick`.
