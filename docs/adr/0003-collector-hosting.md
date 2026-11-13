# ADR 0003: Collector runs in-process by default, standalone optionally

- Status: accepted
- Date: 2026-11-13

## Context

Small installs want one thing to deploy. IIS can stop idle app pools, which would stop an in-process collector. Larger installs want collection separated from serving.

## Decision

`Collector:Mode` is `InProcess` (default), `Standalone`, or `Disabled`. The IIS install guide sets AlwaysRunning, preload, and no idle timeout. The standalone worker uses the same Collector library under a generic host (Windows service, systemd, or container).

## Consequences

One code path, two hosting options. The API must work when the collector is disabled, reading whatever the standalone worker writes.
