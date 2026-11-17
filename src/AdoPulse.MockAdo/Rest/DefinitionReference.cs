namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Builds - List, api-version 7.0, definition DefinitionReference
// https://learn.microsoft.com/en-us/rest/api/azure/devops/build/builds/list?view=azure-devops-server-rest-7.0
public sealed record DefinitionReference(
    int Id,
    string Name,
    string Url,
    string Uri,
    string Path,
    string Type,
    string QueueStatus,
    int Revision,
    TeamProjectReference Project);
