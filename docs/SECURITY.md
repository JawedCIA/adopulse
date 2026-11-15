# Security

AdoPulse holds credentials to Azure DevOps and shows data about pipelines, people, and infrastructure. It will run inside sensitive, air-gapped networks. Security is a design input, not a review step at the end.

## What we protect

| Asset | Why it matters |
|---|---|
| ADO credentials (PATs, service principal secrets, SQL connection strings) | Read access to source, pipelines, and work items across collections |
| User activity data | Personal data; who did what and when |
| Infrastructure details (agent names, hosts, versions) | Useful reconnaissance for an attacker |
| Dashboard integrity | People make operational decisions from it |

## Threats we design against

- A dashboard user trying to reach data or actions beyond their role.
- Stolen or leaked credentials through logs, API responses, the browser, or the repo.
- The app being used as a pivot to call arbitrary internal hosts (SSRF through a profile URL).
- Malicious content coming back from Azure DevOps (a work item title with script in it) and executing in the browser.
- Injection into SQL, WIQL, or OData.
- A compromised or malicious dependency.
- Tampering with the deployment (writable app folder, running as admin).

## Controls

### Authentication

- **On-prem:** Negotiate (Kerberos, NTLM fallback) on IIS or Kestrel.
- **Cloud and container:** OpenID Connect (Entra ID or any OIDC provider), later phase.
- **Development only:** a local mode with a fixed dev user. The app refuses to start in this mode when the environment is not Development.
- **Local accounts:** username and password with a session cookie (F-027, planned).
- Health probes (`/health/live`, `/health/ready`) are the only anonymous endpoints. They answer GET and HEAD only, return just the status word, and are not rate-limited.

How F-025 implements this (`src/AdoPulse.Api/Auth`):

| Setting | Meaning |
|---|---|
| `Auth:Mode` | `Negotiate` or `DevelopmentLocal`. Anything else, or DevelopmentLocal outside the Development environment, fails startup with a specific error. |
| `Auth:Roles:Viewer`, `:Operator`, `:Admin` | Lists of groups (names like `DOMAIN\Group`, or SIDs) granting each role, matched case-insensitively. |
| `Auth:DevelopmentUser:Name`, `:Roles` | Who DevelopmentLocal signs in as (Development only; `appsettings.Development.json` uses `developer` with Admin). |

- Groups come from the signed-in identity: SIDs and their `DOMAIN\Group` names on Windows, role claims from Kerberos with LDAP on Linux. Group lookup on Linux needs LDAP configured on the host; OIDC (later) is the simpler path for containers.
- Roles are only ever issued by the mapping; any role claim arriving with the sign-in is discarded.
- `GET /api/me` (Viewer) returns the user's name and roles, for the UI to show or hide features.

### Authorization

| Role | Can |
|---|---|
| Viewer | See dashboards, aggregated usage |
| Operator | Viewer, plus acknowledge alerts and trigger a manual refresh |
| Admin | Everything, plus manage connection profiles, settings, and see named user activity |

Roles map from AD or OIDC groups in configuration. Every endpoint and hub method has an explicit policy. A fallback policy requires an authenticated user, so a forgotten attribute fails closed. A test enumerates every endpoint and fails the build if one lacks an explicit policy, if anything but the health probes is anonymous, or if a state-changing endpoint skips the antiforgery check.

### Secrets

- Stored encrypted with ASP.NET Data Protection. Keys are persisted to the database or a protected folder and encrypted at rest (DPAPI on Windows, a certificate on Linux).
  - F-020: application name `AdoPulse`; keys in `DataProtection:KeysPath` (default `data/keys`). With `DataProtection:CertificatePath` (a PFX; optional `DataProtection:CertificatePassword` from an environment variable) the keys are encrypted with that certificate; otherwise DPAPI on Windows. Outside Development on other platforms, a missing certificate fails startup. Restrict the keys folder and the PFX to the app identity.
- Write-only through the API: responses return `"hasSecret": true`, never the value.
- Never logged. A logging enricher redacts `Authorization` headers, query strings named like tokens, and known secret fields.
- No secrets in appsettings committed to the repo. Use environment variables, user secrets in development, or the encrypted store.
- Prefer credential-free options: Windows Integrated auth with a gMSA on-prem, managed identity or federated credentials in the cloud.

### Outbound calls

- Only to hosts in configured connection profiles (allowlist enforced in the HTTP handler, not just in validation).
- `https` required, except the mock in Development.
- Redirects to a different host are not followed.
- TLS validation is always on. Internal CAs are trusted by loading a configured PEM bundle in `AdoPulse.AzureDevOps/Http/TlsValidation.cs`, the only place allowed to customize validation.
- Timeouts on every call; no unbounded reads (response size limits).

### Input and output handling

- All SQL goes through EF Core LINQ or `FromSql`/`ExecuteSql` with interpolation, which parameterizes. Raw SQL APIs are banned by verify.sh.
- WIQL and OData filters are built with helper methods that escape literals. User input is never concatenated into a query.
- Data from Azure DevOps is untrusted. React escapes by default; `dangerouslySetInnerHTML` is banned. Links to ADO are built from the configured base URL plus IDs, never taken raw from a response.
- Request DTOs are validated; unknown query parameters are ignored, not echoed.
- Endpoints that accept a body cap its size to what they need: `/api/admin/connections` reads at most 64 KB and answers 413 beyond that (F-020).

### HTTP hardening

| Header | Value |
|---|---|
| Content-Security-Policy | `default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; font-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'` |
| Strict-Transport-Security | `max-age=31536000; includeSubDomains` (outside Development) |
| X-Content-Type-Options | `nosniff` |
| Referrer-Policy | `no-referrer` |
| Permissions-Policy | `camera=(), microphone=(), geolocation=()` |

If a UI library needs inline styles, solve it with a nonce or a hash, never by adding `'unsafe-inline'` to script-src.

- Rate limiting on API and hub endpoints (built-in middleware): one global fixed window per signed-in user, or per client IP when anonymous (`RateLimiting:PermitLimit`, default 600, per `RateLimiting:WindowSeconds`, default 60). Rejections are 429 problems with `Retry-After`. Behind a proxy, configure forwarded headers so the client IP is real (F-064).
- State-changing endpoints require an antiforgery token or a custom header that a cross-site form can't send: the API requires `X-AdoPulse-Request: 1` (`.RequireAntiforgeryHeader()`), and the frontend's API client must send it.
- HSTS is sent over HTTPS only, and never in Development.
- CORS is off by default (same origin). If enabled, origins are listed explicitly.
- Errors use ProblemDetails. Stack traces and exception messages are shown only in Development.

### Privacy

- User activity is aggregated by default. Named detail is Admin-only.
- Retention for activity data defaults to 30 days and is configurable.
- Test fixtures and recorded responses are sanitized: no real names, emails, hostnames, or tokens.

### Supply chain

- Central package management with NuGet lock files and `npm ci` with a committed lockfile. Restores run in locked mode.
- `nuget.config` clears inherited sources, lists exactly one source, and maps every package to it (`packageSourceMapping`), which blocks dependency confusion. Inside an air-gapped network, point that one source at the internal mirror.
- Every new dependency needs approval: name, version, license, reason. Allowed licenses: MIT, Apache-2.0, BSD-2/3-Clause, ISC. Anything else needs an ADR (accepted exceptions: docs/adr/0004-license-exceptions.md).
- `web/.npmrc` sets `ignore-scripts=true`, so npm package install scripts never run, plus `save-exact` and `engine-strict`.
- The production build fails if `web/dist` references any external URL or contains an inline script or style (`web/scripts/check-dist.ts`). Library strings that are never fetched are listed with a reason in its allowlist.
- Avoid packages with recent license changes to commercial terms (for example FluentAssertions 8 and later).
- NuGet audit and `npm audit` run in verify.sh when online.
- An SBOM (CycloneDX) is produced for every release build (packaging phase).
- No postinstall scripts from npm packages unless reviewed.

### Deployment

- Run as a dedicated low-privilege identity (gMSA or app pool identity on IIS, non-root user in containers).
- App folder is read-only for the runtime identity; only the data protection key folder and logs are writable.
- Containers: chiseled or distroless base, read-only root filesystem, no shell needed.
- Database login has only the rights it needs (no `db_owner` at runtime; migrations use a separate identity through `ConnectionStrings:AdoPulseMigrations` and `AdoPulse.Api migrate`).
- Connection strings never appear in logs, validation messages, or migrate output (tested with a sentinel password); EF sensitive data logging is never enabled.

### Auditing

Admin actions (profile created, changed, deleted, secret rotated, role mapping changed) are written to an audit table with who, what, when, and from where. Audit entries are append-only through the app.

F-020 writes `connection.created`, `connection.updated` (with the changed field names), `connection.deleted`, `connection.secret.set`, and `connection.secret.removed` to `AuditEntries`, in the same save as the change. Details never contain secret values. `AdoPulseDbContext` throws on any update or delete of an audit entry. Seeded profiles are audited with the actor `configuration`.

## Security review checklist

Run `/security-review` before finishing any feature that touches auth, secrets, outbound calls, queries, or rendering of ADO data. It checks the diff against this list:

- [ ] Every new endpoint or hub method has an explicit authorization policy
- [ ] No secret can reach a log, response, exception message, or the frontend
- [ ] Outbound calls go through the typed client with the host allowlist
- [ ] Queries are parameterized or built with escaping helpers
- [ ] ADO-sourced text is rendered as text, links are built from the base URL
- [ ] Errors don't leak internals outside Development
- [ ] New dependencies were approved and are recorded
- [ ] Tests cover the denied path (wrong role, missing auth, bad input), not just the happy path

## Reporting a vulnerability

Report privately to the maintainer. Do not open a public issue for security problems.
