namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Definitions - List, api-version 7.0, definition BuildDefinitionReference
// https://learn.microsoft.com/en-us/rest/api/azure/devops/build/definitions/list?view=azure-devops-server-rest-7.0
public sealed record BuildDefinitionReference(
    int Id,
    string Name,
    string Url,
    string Uri,
    string Path,
    string Type,
    string QueueStatus,
    int Revision,
    TeamProjectReference Project,
    AgentPoolQueue Queue,
    string Quality);
