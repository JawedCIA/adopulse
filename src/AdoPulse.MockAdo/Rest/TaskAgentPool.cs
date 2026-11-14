namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Pools - Get Agent Pools, api-version 7.0, definition TaskAgentPool
// https://learn.microsoft.com/en-us/rest/api/azure/devops/distributedtask/pools/get-agent-pools?view=azure-devops-server-rest-7.0
public sealed record TaskAgentPool(
    int Id,
    string Name,
    int Size,
    bool IsHosted,
    bool IsLegacy,
    string PoolType,
    bool AutoProvision,
    bool AutoUpdate,
    DateTimeOffset CreatedOn,
    Guid Scope,
    string Options);
