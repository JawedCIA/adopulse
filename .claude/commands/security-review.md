---
description: Review the current changes against docs/SECURITY.md
---

Review the current uncommitted changes (and the branch diff against main, if on a branch) for security.

1. Read docs/SECURITY.md.
2. Go through every item in its "Security review checklist" and answer each one for this diff with a file and line reference as proof.
3. Also look for: secrets in code, config, fixtures, or logs; missing authorization on endpoints or hub methods; unvalidated input; string-built SQL, WIQL, or OData; ADO text rendered as HTML; outbound calls outside the typed client; overly broad CORS; error responses leaking details; new dependencies not approved.
4. Report findings by severity (high, medium, low) with a concrete fix for each. Do not change code until I confirm, unless a finding is a clear high-severity bug in code written for the current feature.
