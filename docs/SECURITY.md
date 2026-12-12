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
- **Local accounts:** username and password with a session cookie (F-027), for installs outside a Windows domain.
- The web app's files (F-064: scripts, styles, fonts, icons, and `index.html`, served from `wwwroot`) are served without sign-in: they hold no data, and the LocalAccounts sign-in page could not load otherwise. Only GET and HEAD reach them; every API call and hub still requires sign-in. Under IIS with anonymous authentication off, IIS asks for Windows sign-in before serving them anyway. Decision: docs/adr/0007-web-app-files-without-sign-in.md.
- Health probes (`/health/live`, `/health/ready`) are anonymous. They answer GET and HEAD only, return just the status word, and are not rate-limited. In LocalAccounts mode `POST /api/auth/sign-in` is the one other anonymous endpoint; it is not mapped in other modes.

How F-025 implements this (`src/AdoPulse.Api/Auth`):

| Setting | Meaning |
|---|---|
| `Auth:Mode` | `Negotiate`, `LocalAccounts`, or `DevelopmentLocal`. Anything else, or DevelopmentLocal outside the Development environment, fails startup with a specific error. |
| `Auth:Roles:Viewer`, `:Operator`, `:Admin` | Lists of groups (names like `DOMAIN\Group`, or SIDs) granting each role, matched case-insensitively. |
| `Auth:DevelopmentUser:Name`, `:Roles` | Who DevelopmentLocal signs in as (Development only; `appsettings.Development.json` uses `developer` with Admin). |

- Groups come from the signed-in identity: SIDs and their `DOMAIN\Group` names on Windows, role claims from Kerberos with LDAP on Linux. Group lookup on Linux needs LDAP configured on the host; OIDC (later) is the simpler path for containers.
- Roles are only ever issued by the mapping; any role claim arriving with the sign-in is discarded.
- `GET /api/me` (Viewer) returns the user's name and roles, for the UI to show or hide features, plus `mustChangePassword` and `canSignOut` (both false outside LocalAccounts).

#### Local accounts (F-027, `src/AdoPulse.Api/Auth/LocalAccounts`)

| Setting (`Auth:LocalAccounts:`) | Default | Meaning |
|---|---|---|
| `MinimumPasswordLength` | 12 | Between 8 and 128. |
| `BlockedPasswordsPath` | none | Optional file of refused passwords, one per line, compared case-insensitively. A missing file fails startup. |
| `MaxFailedSignIns`, `LockoutMinutes` | 5, 15 | Consecutive failures that lock the account, and for how long. |
| `IdleTimeoutMinutes`, `AbsoluteLifetimeHours` | 30, 12 | The session ends after this long without a request, and this long after sign-in however active. |
| `SignInPermitLimit`, `SignInWindowSeconds` | 10, 60 | Sign-in and password-change attempts per client IP, on top of the global limit. |

- Users live in the `Users` table: username (unique regardless of case), PBKDF2 hash from ASP.NET Core's PasswordHasher (upgraded on sign-in when the hasher asks), role (a role includes those below it), enabled, must-change-password, lockout state, a security stamp, and a version for concurrent edits. Roles for local users come only from this table.
- Passwords: 12 to 128 characters; never containing the username, never one repeated character, never on the blocklist. An air-gapped install cannot ask a breach service, so the blocklist is the way to refuse known-breached passwords. Messages never repeat the password.
- Sign-in answers one 401 problem ("Username or password is incorrect.") for an unknown user, a wrong password, a disabled account, and a locked account, and an unknown username still costs one hash, so neither the answer nor its timing tells which accounts exist.
- The session cookie (`__Host-AdoPulse`; `AdoPulse.Session` in Development, where plain http is allowed) is HttpOnly, SameSite=Strict, and Secure outside Development. It holds only the user id and security stamp, encrypted with Data Protection. Every request reloads the user: a disabled account or a changed stamp ends the session, and roles always come from the database. The stamp changes on sign-out (which ends all of the user's sessions), on a password change or reset, and when an Admin changes the role or disables the account.
- Without a session the API answers a 401 problem with type `urn:adopulse:problem:sign-in-required`, never a redirect. While a user must change their password, everything except `GET /api/me`, `POST /api/me/password`, and sign-out answers 403 with type `urn:adopulse:problem:password-change-required`.
- `POST /api/me/password` checks the current password like sign-in does: wrong ones count toward the same lockout, and the lockout also ends every session, so a stolen session cannot be used to find the password.
- Admins cannot demote, disable, or delete themselves, and the last enabled Admin cannot be removed. If every Admin is lost, `create-admin` on the server makes a new one.
- `AdoPulse.Api create-admin --username <name>` reads the password from standard input only (a hidden prompt, typed twice, on a terminal), never from an argument or environment variable, and works in any auth mode.

### Authorization

| Role | Can |
|---|---|
| Viewer | See dashboards, aggregated usage |
| Operator | Viewer, plus acknowledge alerts and trigger a manual refresh |
| Admin | Everything, plus manage connection profiles, settings, and see named user activity |

Roles map from AD or OIDC groups in configuration. Every endpoint and hub method has an explicit policy. A fallback policy requires an authenticated user, so a forgotten attribute fails closed. A test enumerates every endpoint and fails the build if one lacks an explicit policy, if anything but the health probes (and, in LocalAccounts mode, sign-in) is anonymous, or if a state-changing endpoint skips the antiforgery check.

### Secrets

- Stored encrypted with ASP.NET Data Protection. Keys are persisted to the database or a protected folder and encrypted at rest (DPAPI on Windows, a certificate on Linux).
  - F-064: at startup the app encrypts and decrypts a random value and stops if that fails (on IIS, usually an app pool without Load User Profile, which DPAPI needs). DPAPI keys are readable only by the identity that wrote them: a changed app pool identity means saved secrets must be re-entered, unless a certificate protects the keys (docs/INSTALL-IIS.md).
  - F-020: application name `AdoPulse`; keys in `DataProtection:KeysPath` (default `data/keys`). With `DataProtection:CertificatePath` (a PFX; optional `DataProtection:CertificatePassword` from an environment variable) the keys are encrypted with that certificate; otherwise DPAPI on Windows. Outside Development on other platforms, a missing certificate fails startup. Restrict the keys folder and the PFX to the app identity.
- Write-only through the API: responses return `"hasSecret": true`, never the value.
- Never logged. The Azure DevOps client (F-021) writes no logs and does not use IHttpClientFactory, so no HTTP logging sees its headers; its error messages are written by the client and never contain a secret, a header, or a response body. Log-capture tests (F-020, F-021, F-027) run sentinel tokens and passwords through every path and prove they never reach a log, a response, or the audit log.
- No secrets in appsettings committed to the repo. Use environment variables, user secrets in development, or the encrypted store.
- F-075: in containers, secrets are Docker secret files, never environment variables. With `Secrets:Directory` set, each file in that folder is one setting (`DataProtection__CertificatePassword` sets `DataProtection:CertificatePassword`), read by the app and its command-line tools (`Hosting/SecretFiles.cs`); a folder that does not exist stops startup. A Data Protection certificate that will not open names `DataProtection:CertificatePassword`, never the password. `create-admin --generate-password` (for unattended setups such as the demo) prints a 24-character random password once and makes the account change it at the first sign-in.
- `verify.sh` scans for secrets with gitleaks twice: the committed history (`gitleaks detect`), and the working tree as it would be committed (tracked files plus new files that are not ignored, `gitleaks dir`), so a secret is caught before it is committed, not after. Ignored local files such as `data/keys` are not scanned.
- Prefer credential-free options: Windows Integrated auth with a gMSA on-prem, managed identity or federated credentials in the cloud.

### Outbound calls

- Only to hosts in configured connection profiles (allowlist enforced in the HTTP handler, not just in validation).
- `https` required, except the mock in Development.
- Redirects to a different host are not followed.
- TLS validation is always on. Internal CAs are trusted by loading a configured PEM bundle in `AdoPulse.AzureDevOps/Http/TlsValidation.cs`, the only place allowed to customize validation.
- Timeouts on every call; no unbounded reads (response size limits).

How F-021 implements this (`src/AdoPulse.AzureDevOps`): one client per profile, its requests passing, outermost first, through the circuit breaker and retries, the host allowlist, PAT authentication, the response cap, and the socket handler.

- Host allowlist: a request whose scheme, host, or port differs from the profile's base URL is refused before it is sent (`Http/HostAllowlistHandler.cs`).
- Redirects are never followed, to any host; a 3xx is an error telling the Admin to check the base URL.
- Credentials: a PAT is sent as Basic with an empty username. A Windows account (`WindowsCredentials`, `DOMAIN\user` or `user@domain` plus its password) and the app's own identity (`Integrated`) are offered only to Negotiate and NTLM, never Basic or Digest, and only for URLs under the base URL. On Linux, NTLM needs the `gss-ntlmssp` package and Kerberos a configured `krb5.conf`; `Integrated` runs only where the app has a domain identity (an IIS app pool or gMSA on Windows).
- A stored secret is reused only within the same auth mode: switching between a PAT and a Windows password needs the new secret, so one is never sent as the other.
- TLS: always validated. A profile's PEM bundle adds its internal CA as a trusted root for that profile only; a host-name mismatch is never excused. Revocation is not checked for chains that end at a bundle CA, because internal CAs in an air-gapped network often publish no reachable revocation list.
- Limits (`AzureDevOps:Client:TimeoutSeconds`, default 30; `AzureDevOps:Client:MaxResponseMegabytes`, default 16). A request may ask the response cap for only its first bytes (`ResponseLimitHandler.ReadAtMost`, used for attachment content, F-045): the cap keeps that many bytes of a successful body and closes the download, so a large file is never read whole and never refused for its size.
- Resilience, hand-written to avoid importing Polly: reads are retried on network errors, timeouts, 429, 502, 503, and 504, up to 3 attempts with exponential backoff (1 s, then 2 s, scaled by jitter to 50-100%); Retry-After is honored up to 60 seconds, and a longer wait fails as rate limited; 400, 401, 403, and 404 are never retried. A circuit breaker per profile opens after 5 consecutive failed requests (5xx, 429, network, timeout) and fails fast for 30 seconds.
- Test connection (`POST /api/admin/connections/{id}/test`, Admin, antiforgery header, `RateLimiting:ConnectionTestPermitLimit` per user, default 10 per window) decrypts the secret in memory for the call only.

### Alert destinations (F-061)

Alerts are the only outbound calls that do not go to Azure DevOps. They go only to the destinations an Admin sets in the alert settings (one SMTP relay and one webhook URL), never to an address taken from Azure DevOps data or a request.

- Email is sent by AdoPulse's own small SMTP client (`Alerting/EmailChannel.cs`): TLS from the start (implicit) or STARTTLS before anything else is sent; a server that does not offer STARTTLS is refused, so nothing, sign-in included, is ever sent in plain text. The webhook must be https.
- TLS is always validated. The settings' optional PEM bundle trusts an internal CA through `AdoPulse.AzureDevOps/Http/TlsValidation.cs`, as for connections; a wrong host name is never excused.
- Timeouts (30 seconds for email, 10 for the webhook), no redirects (a 3xx is an error), and one retry for the webhook on a server error, 429, network error, or timeout.
- The SMTP password and the webhook secret (sent as `X-AdoPulse-Webhook-Secret`) are encrypted with Data Protection under their own purpose, write-only through the API (`hasSmtpPassword`, `hasWebhookSecret`), never logged, and never in an audit entry. Delivery errors are written by AdoPulse and carry status codes, never secrets or the server's replies.
- Header values are stripped of line breaks and the subject and body are encoded, so alert text cannot add mail headers or recipients. Payloads carry only the alert: its rule, subject, what was measured, and times.
- At most `Alerting:MaxPerChannelPerHour` notifications per channel per hour; the rest are dropped, recorded, and counted on the Alerts page. The test buttons share the Test connection rate limit.

### Input and output handling

- All SQL goes through EF Core LINQ or `FromSql`/`ExecuteSql` with interpolation, which parameterizes. Raw SQL APIs are banned by verify.sh.
- WIQL and OData filters are built with helper methods that escape literals. User input is never concatenated into a query.
- Data from Azure DevOps is untrusted. React escapes by default; `dangerouslySetInnerHTML` is banned. Links to ADO are built from the configured base URL plus IDs, never taken raw from a response.
- Request DTOs are validated; unknown query parameters are ignored, not echoed.
- Endpoints that accept a body cap its size to what they need: `/api/admin/connections` reads at most 64 KB and answers 413 beyond that (F-020).

### Attachment content (F-045)

To flag a file whose name hides what it is (an executable renamed `.txt`), the attachments job reads the start of each new attachment's content. What it does, and does not do:

- Reads at most the first 512 bytes of each attachment, with Attachments - Get, from the connection profile's own server only (the host allowlist above applies). The download is closed after those bytes; the rest of the file is never transferred.
- Keeps nothing of the content. The bytes live in memory only long enough to compare them with known file signatures; what is stored is the detected type (for example `windowsExecutable`, `zip`, `text`) and whether the file name's extension fits it.
- Never runs, opens, unpacks, or renders a file, and never logs its bytes.
- Each attachment is read once. At most `Collector:Jobs:Attachments:MaxInspectionsPerRun` (default 500) per collection per run, within the run's time budget; after three failed reads in a row the rest wait for the next run.
- `Collector:Jobs:Attachments:InspectContent` set to `false` turns reading off entirely. The attachments page still lists files, with "not checked yet" as their type.
- A file name cut to fit storage (200 characters) keeps its extension, so a long name cannot hide it.

What it cannot catch, so it is an integrity check and not a virus scanner:

- What is inside an archive: a ZIP named `.zip` holding an executable looks like a ZIP.
- Encrypted or compressed content, and formats it has no signature for (shown as "unknown", never flagged).
- A script saved as text: without a `#!` line it reads as text, so a `.ps1` renamed `.txt` is not flagged.
- An extension it does not know: only listed extensions are compared, so a rare one is never flagged.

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
- Compression (F-024) only for the Ops read endpoints under `/api/ops`, with Brotli or gzip for bodies of at least `ResponseCompression:MinimumBytes` (default 1024), switchable with `ResponseCompression:Enabled`. Their bodies carry no secrets and reflect no user input, so compression cannot leak anything through size (the BREACH class of attacks); every other response is sent uncompressed. The same endpoints send a weak ETag and `Cache-Control: private, no-cache`, and answer a matching If-None-Match with 304 only after authorization.
- The OpenAPI document is not served outside Development (F-024): production gives no map of the API.

### Live updates hub (F-026)

`/hubs/live` tells browsers when a collector run finishes, so they refetch sooner than their timers would.

- Authorization: the hub's endpoints and the hub class both require the Viewer policy; the endpoint test enumerates the hub's endpoints like every other. A user without a role gets 403, an anonymous one 401. While a local user must change their password the hub answers 403 like everything else.
- Antiforgery: every hub request needs `X-AdoPulse-Request: 1`, negotiation included (the client sends it), except a GET that names a negotiated connection (`?id=`). Browsers cannot add headers to a WebSocket or EventSource request, so those carry the id instead, which only the page that negotiated (with the header) knows. A GET without an id, which would open a connection without negotiating, is refused with 400, so another site cannot open a hub connection with the user's credentials.
- Joining: `Join` accepts only the id of an existing connection profile; anything else is refused with "Unknown connection." Every Viewer may follow every connection, as on the pages.
- Messages carry no data: `dataChanged` holds only the connection id, the collection name, the job name, and the finish time. The browser then reads data through the normal API endpoints, which check the user's access on every request.
- A hub connection lives longer than one request. A session that expires closes it (`CloseOnAuthenticationExpiration`), and the client reconnects and is checked again; a user disabled mid-connection keeps receiving these data-free messages until then, and cannot read any data.
- The hub is rate-limited like the API (one negotiation and one connection per connect). Content-Security-Policy `connect-src 'self'` covers the same-origin WebSocket (`ws:`/`wss:` on the page's host, CSP Level 3); a browser that blocks it falls back to server-sent events or long polling over the same origin, and polling keeps the pages current regardless.

### Request measuring (F-051)

For the Platform page, AdoPulse measures its own requests to Azure DevOps. What it keeps, and does not keep:

- Per connection, per minute, per API area (`core`, `distributedtask`, `build`, `wit`, `test`, `git`, `analytics`, or `other`, read from the URL path): how many requests ended each way (success, client error, throttled, server error, timeout, network error, refused by the open circuit breaker), their total and longest duration, and counts in fixed latency buckets.
- One row per availability check: collection, time, outcome, and duration.
- The names, states, and last update times of projects stuck being created or deleted, as Projects - List returns them.
- Never a URL, query string, project or work item name from a request, response body, header, token, or user name. Nothing is logged per request.
- Kept `Database:Retention:PlatformDays` days (default 14).
- The availability check is one extra read per collection per minute (Projects - List with `$top=1`), to the connection's own server only. Turn it off with `Collector:Jobs:Platform:Enabled` set to `false`; the page then shows what other jobs' requests measured, without availability.

### User activity (F-050)

The Usage page counts who was active, from fields Azure DevOps documents: who last changed a work item (`System.ChangedBy`), who a build was requested for (`requestedFor`), who opened a pull request (`createdBy`), and who pushed code (`pushedBy`).

- What is stored: per person, project, hour, and kind of activity, a count; the person as their Azure DevOps identity id, display name, and account name. Never a work item title, branch, commit message, file, or anything else from the item.
- Who sees what: `GET /api/usage` (Viewers) returns counts only, never a name, account, or id; a test checks the response for them. `GET /api/admin/usage/people` (Admins only) returns names, and the browser of a user who is not an Admin never asks for it.
- Kept `Database:Retention:ActivityDays` days (default 30); turn collecting off with `Collector:Jobs:Usage:Enabled` set to `false`.
- Not counted: people who only read (open a board, browse code, view a build). For sessions and load, Admins follow a link to the server's own activity log page (`{base URL}/_oi/`), which opens in their own browser; AdoPulse never reads that page or the server's databases (auditing is not available for Azure DevOps Server, and Microsoft warns against using its databases directly).
- Build service accounts appear as people when builds run for them; Learn documents no way to tell them apart.

### Project access (F-052)

The Access page shows who can reach which project and through which group. It is read from Azure DevOps live, when an Admin asks, and never stored.

- What is read: Identities - Read Identities (search by name, account, or email, and group membership) and Teams - Get Teams and Get Team Members, with the connection's own account, from the connection's own server only.
- Nothing is stored: answers live in memory for 5 minutes per connection and question (so a second look does not ask the server again) and are then dropped; nothing is written to the database or logged.
- Who may ask: Admins only (`/api/admin/access/*`); other users see that the page is for administrators, and their browser never asks.
- Limits: `RateLimiting:AccessPermitLimit` requests per Admin per window (default 30), at most 20 search matches, and a walk up the memberships of at most 5 levels and 500 groups.
- A connection whose account may not read identities gets a plain "not permitted" explanation; Azure DevOps' own message is never passed on.
- What it cannot show: access levels (Basic, Stakeholder) and exact permissions; an AD group's members are as complete as the server's synced copy of the directory.

### Privacy

- User activity is aggregated by default. Named detail is Admin-only.
- Retention for activity data defaults to 30 days and is configurable.
- Deployments in progress (F-088) keep the environment or stage, pipeline, release name, state, and times of each deployment not finished yet, from the profile's own host; no person (requestedBy, requestedFor, approvers) is stored or returned.
- The wall (F-086) shows people active as counts only (`/api/ops/wall/today` never returns a name or account), so a TV in a shared room shows no one's activity; it is a normal page behind the normal sign-in, with no display key or other sign-in method.
- Task usage (F-085) keeps only what a timeline says about tasks: each task's id, name, and version, with the pipeline and the run read. It reads timelines the builds job already may read, from the profile's own host, and stores no logs, variables, people, or task inputs.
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
- The Package workflow (`.github/workflows/package.yml`, F-082) runs only when started by hand and builds in the dev container behind the full gate. It is read-only except its separate release job (`contents: write`), which only creates or updates a **draft** release; a published release is never changed. It uses only GitHub's own actions (checkout, upload-artifact, download-artifact), pinned by full commit SHA, and no secret but `GITHUB_TOKEN`. Inputs and ref names reach scripts only through `env:`, never as `${{ }}` inside a script, so a crafted branch or tag name cannot inject commands; a tag must be a version. `tests/AdoPulse.Architecture.Tests/WorkflowTests.cs` enforces these rules for every workflow. Each package ships with a `.sha256` file.
- The CI workflow (`.github/workflows/ci.yml`, F-083) runs the full gate on every push and on pull requests to main. It only reads (`contents: read`), uses only actions/checkout pinned by full commit SHA, holds no secrets, and publishes nothing. It never uses `pull_request_target`, so a pull request from a fork runs with a read-only token and no secrets, and the repository's Actions setting makes it wait for the owner's approval. The same workflow tests enforce this.
- No postinstall scripts from npm packages unless reviewed.

### Deployment

- Run as a dedicated low-privilege identity (gMSA or app pool identity on IIS, non-root user in containers).
- App folder is read-only for the runtime identity; only the data protection key folder and logs are writable.
- Containers (F-075): the chiseled ASP.NET runtime (no shell, no package manager), pinned by digest, as uid 1654; the app's files belong to root, and only `/data` and `/tmp` are writable. The compose files run every service with a read-only filesystem, all Linux capabilities dropped, and `no-new-privileges`, publish plain HTTP on 127.0.0.1 only (the sign-in cookie is HTTPS-only, and browsers excuse `localhost` alone), and serve HTTPS with a mounted certificate. The mock is never in AdoPulse's image. tests/AdoPulse.Architecture.Tests/ContainerTests.cs checks these rules, and tests/container/smoke.sh checks the running images.
- Docker demo (F-075): `demo-init` makes a throwaway CA and certificates, the PAT, and a key-protection certificate in the demo's own volume. AdoPulse trusts the demo CA for the seeded demo connection only, so TLS validation stays on and plain http is still refused outside Development. `Demo:Enabled` makes every page say the data is simulated.
- Database login has only the rights it needs (no `db_owner` at runtime; migrations use a separate identity through `ConnectionStrings:AdoPulseMigrations` and `AdoPulse.Api migrate`).
- Connection strings never appear in logs, validation messages, or migrate output (tested with a sentinel password); EF sensitive data logging is never enabled.

### Auditing

Admin actions (profile created, changed, deleted, secret rotated, role mapping changed) are written to an audit table with who, what, when, and from where. Audit entries are append-only through the app.

F-027 writes `auth.sign-in.succeeded`, `auth.sign-in.failed`, `auth.locked-out`, `auth.signed-out`, `user.password.changed`, `user.password.change-failed`, `user.created`, `user.updated` (with the role and enabled changes), `user.password.reset`, and `user.deleted`. Sign-in attempts use the actor `anonymous` and target the account only when the username exists: an unknown name is never recorded, because it may be a password typed into the wrong field. `create-admin` uses the actor `command-line`. Audit retention is not defined yet; failed sign-ins on an exposed install can grow the table.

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

Report privately through GitHub: the repository's **Security** tab, **Report a vulnerability** (private vulnerability reporting). Only the maintainer sees the report. Do not open a public issue, discussion, or pull request for security problems.

Include the version or commit, how to reproduce it, and what an attacker gains. Never include secrets, tokens, or data from a real Azure DevOps instance.
