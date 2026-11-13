---
description: Verify and close a feature in FEATURES.md
argument-hint: F-xxx
---

Close feature $ARGUMENTS. Be strict and honest.

1. Run the full gate: `./verify.sh`. If it fails, fix the problems or report them. Do not continue to step 2 with a failing gate.
2. For each acceptance criterion of $ARGUMENTS, find the test that proves it. Tick the box only if that test exists and passed. Add each test under Evidence as `- test: path/to/file::test name`.
3. If any criterion has no proving test, leave it unticked, keep the status `in-progress`, and tell me what is missing.
4. Check that no `TODO(F-xxx)` or `NotImplementedException` for this feature remains.
5. Check that docs touched by this change are updated (ARCHITECTURE endpoints table, MOCK-ADO, SECURITY, README, config examples).
6. If the feature touches auth, secrets, outbound calls, queries, or renders ADO data, run the `/security-review` checklist first.
7. Only when all of the above hold: set status to `done` and run `./verify.sh` one last time.
8. Give me a summary: what was built, which tests prove it, anything deferred or worth a follow-up feature, and a suggested commit message.
