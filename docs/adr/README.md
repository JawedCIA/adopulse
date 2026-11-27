# Architecture decision records

One file per decision: `NNNN-short-title.md` with Status, Date, Context, Decision, Consequences, and Alternatives. Changing the stack, adding a large dependency, or changing a security control needs an ADR first.

| ADR | Decision |
|---|---|
| 0001 | Technology stack |
| 0002 | Mock-first development |
| 0003 | Collector runs in-process by default, standalone optionally |
| 0004 | License exceptions for the Inter font and build-time tools |
| 0005 | SQLite only for now; SQL Server deferred pending a licensing review |
| 0006 | A local lab Azure DevOps Server for validation, by hand and opt-in automated (amends 0002) |
| 0007 | The web app's files are served without sign-in (no data; GET and HEAD only) |
