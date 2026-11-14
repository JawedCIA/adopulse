namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Agents - List, api-version 7.0, definition TaskAgentReference
// https://learn.microsoft.com/en-us/rest/api/azure/devops/distributedtask/agents/list?view=azure-devops-server-rest-7.0
public sealed record TaskAgentReference(
    int Id,
    string Name,
    string Version,
    bool Enabled,
    string Status,
    string OsDescription,
    string ProvisioningState);
