# ADR 0004: License exceptions for the Inter font and build-time tools

- Status: accepted
- Date: 2026-11-14

## Context

docs/SECURITY.md allows MIT, Apache-2.0, BSD-2/3-Clause, and ISC without review; anything else needs an ADR. The frontend (F-002) brings in packages outside that list. One of them ships to users: the Inter font that the brand requires (assets/brand/BRAND.md). The rest only run while building or testing, and none of their code ends up in `web/dist`.

## Decision

These licenses are accepted for the packages listed:

| License | Package | Ships to users | Why it is acceptable |
|---|---|---|---|
| OFL-1.1 | @fontsource-variable/inter | Yes (font files in the build) | The SIL Open Font License allows bundling and redistribution with software; the only conditions are keeping the license and not selling the font on its own. |
| MPL-2.0 | axe-core | No (tests only) | File-level copyleft that applies only if we modify and distribute axe-core files. We do neither. |
| MPL-2.0 | lightningcss and its platform binaries (via Tailwind) | No (build only) | Same as above. Its output, our CSS, is not covered by the license. |
| 0BSD, BlueOak-1.0.0, Python-2.0, CC0-1.0 | tslib, minimatch, lru-cache, graceful-fs, argparse, language-subtag-registry | No (build and test tooling) | Permissive licenses with no conditions beyond keeping the notice. |
| 0BSD | tslib (as a dependency of echarts, F-031) | Yes (in the web bundle) | Amended 2026-11-17: Apache ECharts imports tslib's helpers at run time. 0BSD is more permissive than MIT: it allows use and redistribution with no conditions at all, not even keeping the notice. |
| CC-BY-4.0 | caniuse-lite | No (build only) | Browser-support data used while building; attribution is kept in the package. |

Any other package under one of these licenses still needs approval as a new dependency (AGENTS.md rule 7). A shipped package under any license outside the SECURITY.md list needs its own ADR.

## Consequences

- The release notes and the SBOM (planned for packaging) must include the OFL notice for Inter.
- Air-gapped import reviews can rely on this table for the build toolchain.

## Alternatives considered

- System font stack instead of Inter: no license question, but loses the brand typeface and renders differently on every OS.
- Writing accessibility checks by hand instead of axe-core: far weaker coverage for a test-only dependency.
