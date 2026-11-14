# ADR 0005: SQLite only for now; SQL Server deferred pending a licensing review

- Status: accepted
- Date: 2026-11-14
- Changes: ADR 0001 (storage "SQL Server and SQLite first")

## Context

F-022 added EF Core with SQLite and SQL Server providers. A license check of every package the API ships found that the SQL Server provider pulls in two packages under the proprietary *Microsoft Software License Terms*, through Microsoft.Data.SqlClient 6.1 (the minimum for EF Core 10):

- `Microsoft.Data.SqlClient.SNI.runtime`: the native Windows networking library. Its terms mark it as Distributable Code, so shipping it inside an application is allowed.
- `Microsoft.Identity.Client.NativeInterop`: the native Windows sign-in broker for interactive Entra ID login, pulled in through `Microsoft.Identity.Client.Broker`. Its terms list distributing the software among the things you may not do, and include no Distributable Code clause.

docs/SECURITY.md allows MIT, Apache-2.0, BSD, and ISC without an ADR, and every package has to be imported and vetted for the air-gapped target network.

## Decision

Ship SQLite only for now. The SQL Server provider, its context, and its migrations are removed. `Database:Provider=SqlServer` fails at startup with a message pointing here. SQL Server returns through its own feature (F-065) once the licensing question is settled, for example by:

- confirming with legal or the vetting team that both packages may be redistributed, or
- excluding `Microsoft.Identity.Client.Broker` and proving against a real SQL Server (F-003) that connections work without it.

The design stays provider-ready: `AdoPulseDbContext` is a base type, each provider gets its own subclass and migration set, and times are stored as UTC.

## Consequences

- Every package the API ships is MIT or Apache-2.0 (12 third-party packages as of F-022).
- SQLite suits single-node installs. Larger or highly available installs wait for SQL Server (F-065) or PostgreSQL (F-063).
- The stack table in AGENTS.md and the README say SQLite now, SQL Server later.

## Alternatives considered

- Accept both packages with an ADR: rejected for now because the broker's redistribution terms are unclear.
- Exclude the broker now: plausible, but cannot be proven without a real SQL Server in this environment.
