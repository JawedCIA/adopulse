using System.Text.Json.Serialization;

namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Agents - List, api-version 7.0, definition TaskAgent
// https://learn.microsoft.com/en-us/rest/api/azure/devops/distributedtask/agents/list?view=azure-devops-server-rest-7.0
public sealed record TaskAgent(
    int Id,
    string Name,
    string Version,
    string OsDescription,
    bool Enabled,
    string Status,
    string ProvisioningState,
    int MaxParallelism,
    DateTimeOffset CreatedOn,
    DateTimeOffset StatusChangedOn,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskAgentJobRequest? AssignedRequest,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskAgentJobRequest? LastCompletedRequest,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? SystemCapabilities);
