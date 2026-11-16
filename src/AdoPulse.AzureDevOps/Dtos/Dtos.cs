using System.Text.Json.Serialization;

namespace AdoPulse.AzureDevOps.Dtos;

// The client's own view of Azure DevOps 7.0 responses, written from the Microsoft Learn REST reference
// (tests/fixtures/ado-7.0 lists the definitions). Never shared with the mock. Only fields the app uses
// are mapped; unknown fields are ignored, optional ones are nullable, and enums stay strings so a
// value the spec does not list never breaks reading.

/// <summary>The { count, value } envelope of list responses.</summary>
public sealed class ListEnvelope<T>
{
    public int? Count { get; init; }

    public List<T>? Value { get; init; }
}

/// <summary>TeamProjectReference (core/projects/list).</summary>
public sealed class TeamProject
{
    public Guid Id { get; init; }

    public string? Name { get; init; }

    public string? Description { get; init; }

    public string? Url { get; init; }

    /// <summary>ProjectState, for example wellFormed.</summary>
    public string? State { get; init; }

    public int? Revision { get; init; }

    /// <summary>ProjectVisibility, for example private.</summary>
    public string? Visibility { get; init; }

    public DateTimeOffset? LastUpdateTime { get; init; }
}

/// <summary>TaskAgentPool (distributedtask/pools/get-agent-pools).</summary>
public sealed class AgentPool
{
    public int Id { get; init; }

    public string? Name { get; init; }

    public bool? IsHosted { get; init; }

    public bool? IsLegacy { get; init; }

    /// <summary>TaskAgentPoolType, for example automation.</summary>
    public string? PoolType { get; init; }

    /// <summary>TaskAgentPoolOptions, a flags enum written as text.</summary>
    public string? Options { get; init; }

    public int? Size { get; init; }

    public Guid? Scope { get; init; }

    public bool? AutoProvision { get; init; }

    public bool? AutoUpdate { get; init; }

    public DateTimeOffset? CreatedOn { get; init; }
}

/// <summary>TaskAgent (distributedtask/agents/list).</summary>
public sealed class Agent
{
    public int Id { get; init; }

    public string? Name { get; init; }

    public string? Version { get; init; }

    public string? OsDescription { get; init; }

    public bool? Enabled { get; init; }

    /// <summary>TaskAgentStatus, for example online.</summary>
    public string? Status { get; init; }

    public string? ProvisioningState { get; init; }

    public int? MaxParallelism { get; init; }

    public DateTimeOffset? CreatedOn { get; init; }

    public DateTimeOffset? StatusChangedOn { get; init; }

    public JobRequest? AssignedRequest { get; init; }

    public JobRequest? LastCompletedRequest { get; init; }

    /// <summary>Capability name to value; any non-text value is kept as its JSON text.</summary>
    [JsonConverter(typeof(TextValueDictionaryConverter))]
    public Dictionary<string, string?>? SystemCapabilities { get; init; }
}

/// <summary>TaskAgentJobRequest (distributedtask/pools/{poolId}/jobrequests and nested in agents).</summary>
public sealed class JobRequest
{
    public long RequestId { get; init; }

    public DateTimeOffset? QueueTime { get; init; }

    public DateTimeOffset? AssignTime { get; init; }

    public DateTimeOffset? ReceiveTime { get; init; }

    public DateTimeOffset? FinishTime { get; init; }

    /// <summary>TaskResult, for example succeeded; null while running.</summary>
    public string? Result { get; init; }

    public string? JobName { get; init; }

    public Guid? JobId { get; init; }

    public Guid? PlanId { get; init; }

    public string? PlanType { get; init; }

    public int? PoolId { get; init; }

    public Guid? ScopeId { get; init; }

    public AgentReference? ReservedAgent { get; init; }

    public OrchestrationOwner? Definition { get; init; }

    public OrchestrationOwner? Owner { get; init; }
}

/// <summary>TaskAgentReference.</summary>
public sealed class AgentReference
{
    public int Id { get; init; }

    public string? Name { get; init; }

    public string? Status { get; init; }

    public bool? Enabled { get; init; }

    public string? Version { get; init; }

    public string? OsDescription { get; init; }
}

/// <summary>TaskOrchestrationOwner: the pipeline definition or run that owns a job.</summary>
public sealed class OrchestrationOwner
{
    public int Id { get; init; }

    public string? Name { get; init; }
}
