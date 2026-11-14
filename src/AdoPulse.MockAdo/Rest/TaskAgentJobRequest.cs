using System.Text.Json.Serialization;

namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Agents - List, api-version 7.0, definition TaskAgentJobRequest
// https://learn.microsoft.com/en-us/rest/api/azure/devops/distributedtask/agents/list?view=azure-devops-server-rest-7.0
// (The pools/{poolId}/jobrequests route itself is not documented for 7.0; see Open questions.)
public sealed record TaskAgentJobRequest(
    long RequestId,
    DateTimeOffset QueueTime,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? AssignTime,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ReceiveTime,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? FinishTime,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Result,
    string PlanType,
    Guid PlanId,
    Guid JobId,
    string JobName,
    Guid ScopeId,
    int PoolId,
    TaskOrchestrationOwner Definition,
    TaskOrchestrationOwner Owner,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskAgentReference? ReservedAgent);
