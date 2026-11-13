---
description: Add an endpoint to the mock Azure DevOps Server
argument-hint: HTTP method and route, for example GET _apis/distributedtask/pools
---

Add `$ARGUMENTS` to the mock ADO server, following docs/MOCK-ADO.md.

1. Confirm a feature in FEATURES.md covers this endpoint. If not, run the /new-feature flow first.
2. Find the route and response definition in the 7.0 spec. Quote the spec file and definition name. If you can't find it, stop and ask; do not invent fields.
3. Add the endpoint to the tables in docs/ARCHITECTURE.md and docs/MOCK-ADO.md.
4. Write the fixture (fake data only) and the contract test first.
5. Implement the route against the simulation engine state, including api-version check, auth, paging if the endpoint is a list, and ADO-style errors for unknown IDs.
6. Add tests for 401, unknown ID, paging, and the chaos behaviors that apply.
7. Run `./verify.sh --quick`, then report.
