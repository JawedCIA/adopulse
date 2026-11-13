# ADR 0002: Mock-first development

- Status: accepted
- Date: 2026-11-13

## Context

Development happens outside the target network with no access to a real Azure DevOps Server 2022.

## Decision

Build a fake Azure DevOps Server (`AdoPulse.MockAdo`) with a simulation engine, based on Microsoft's published REST specs for api-version 7.0. The app talks to it through the same typed client and configuration it will use against the real server. The mock does not share DTOs with the client.

Contract tests compare mock responses to spec-derived fixtures and can run against recorded real responses later.

## Consequences

- All features can be built and tested end to end without network access.
- Some differences between docs and the real server will only show up in the target network. We plan a short validation sprint and track open questions in docs/MOCK-ADO.md.
- The mock is real code that needs tests and maintenance.
