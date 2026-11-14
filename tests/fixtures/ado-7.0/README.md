# ADO 7.0 contract fixtures

Property names, types, and enum values for the Azure DevOps Server 2022 (api-version 7.0) definitions the
mock serves, transcribed from the Microsoft Learn REST reference (each file names its source page). The
`MicrosoftDocs/vsts-rest-api-specs` repository named in docs/MOCK-ADO.md is no longer available, so Learn is
the source of truth.

Types: `string`, `integer`, `boolean`, `date-time`, `uuid`, `object`, `array`, or the name of another
definition or enum in this folder. Contract tests (F-012, F-017) check every mock response against these
files. No real data: these files describe shapes only.
