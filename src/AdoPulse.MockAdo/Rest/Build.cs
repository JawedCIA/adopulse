using System.Text.Json.Serialization;

namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Builds - List and Builds - Get, api-version 7.0, definition Build
// https://learn.microsoft.com/en-us/rest/api/azure/devops/build/builds/list?view=azure-devops-server-rest-7.0
// Fields the mock never sends are listed under Open questions in docs/MOCK-ADO.md.
public sealed record Build(
    int Id,
    string BuildNumber,
    string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Result,
    DateTimeOffset QueueTime,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? StartTime,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? FinishTime,
    string Url,
    string Uri,
    DefinitionReference Definition,
    TeamProjectReference Project,
    AgentPoolQueue Queue,
    string Priority,
    string Reason,
    string SourceBranch,
    string SourceVersion,
    TaskOrchestrationPlanReference OrchestrationPlan,
    IReadOnlyList<TaskOrchestrationPlanReference> Plans,
    DateTimeOffset LastChangedDate,
    IdentityRef RequestedFor,
    bool RetainedByRelease,
    IReadOnlyList<string> Tags);
