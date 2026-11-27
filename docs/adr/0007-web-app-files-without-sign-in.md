# ADR 0007: The web app's files are served without sign-in

- Status: accepted
- Date: 2026-11-24
- Amends: the security rule "no anonymous endpoints except health probes and sign-in" (AGENTS.md, docs/SECURITY.md)

## Context

F-064 makes the API serve the built web app, so one site serves everything. Two pieces are needed: static file serving for the app's files (scripts, styles, fonts, icons) and a fallback route that answers app paths such as `/agents` with `index.html`. In LocalAccounts mode the browser must load the app before anyone has signed in, to show the sign-in page. The rule allowed only the health probes and `POST /api/auth/sign-in` to be anonymous.

## Decision

The web app's files and the fallback route are served without sign-in.

- They hold no data: only the compiled app, its styles and fonts, and `index.html`. Every API endpoint and hub still requires sign-in and an explicit policy.
- The fallback answers GET and HEAD only, serves only `index.html`, and never answers `/api`, `/hubs`, `/health`, `/openapi`, or a path that names a file.
- Static files are served before authentication; responses carry the same security headers and Content Security Policy as the rest of the app.
- The endpoint test allows exactly three anonymous routes (the two health probes and the fallback) plus sign-in in LocalAccounts mode, and a test proves the fallback is the only addition.
- Under IIS with anonymous authentication off (the install guide's setting), IIS asks for Windows sign-in before serving even these files.

## Consequences

- Someone who can reach the server, but cannot sign in, can download the app's code. It contains no secrets (the gate scans the build and the IIS package with gitleaks and refuses external URLs), so this reveals the UI, not data.
- The LocalAccounts sign-in page works without a separate unauthenticated page.

## Alternatives

- **Require sign-in for the files too:** works for Negotiate under IIS (and the install guide does this through IIS), but breaks LocalAccounts, whose sign-in page is part of the app.
- **A separate, minimal sign-in page:** duplicates UI and styling for little gain, since the app's files hold no data.
