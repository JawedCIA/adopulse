using System.Text.Json.Serialization;

namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Environments - List, api-version 7.0, definition EnvironmentInstance
// https://learn.microsoft.com/en-us/rest/api/azure/devops/distributedtask/environments/list?view=azure-devops-server-rest-7.0
public sealed record EnvironmentInstance(
    int Id, string Name, string Description, IdentityRef CreatedBy, DateTimeOffset CreatedOn, IdentityRef LastModifiedBy,
    DateTimeOffset LastModifiedOn, EnvironmentProject Project, IReadOnlyList<object> Resources);

/// <summary>ProjectReference inside EnvironmentInstance: id and name.</summary>
public sealed record EnvironmentProject(Guid Id, string Name);

// Source: Microsoft Learn, Environmentdeployment Records - List, api-version 7.0, definition EnvironmentDeploymentExecutionRecord
// https://learn.microsoft.com/en-us/rest/api/azure/devops/distributedtask/environmentdeployment-records/list?view=azure-devops-server-rest-7.0
// resourceId is left out: the mock's environments have no resources (open question). A deployment not finished yet
// (F-088) has no result and finishTime, and one still waiting no startTime either; they are omitted, not null.
public sealed record EnvironmentDeploymentExecutionRecord(
    long Id, int EnvironmentId, TaskOrchestrationOwner Definition, TaskOrchestrationOwner Owner, string PlanType, Guid PlanId, Guid ScopeId,
    Guid ServiceOwner, string RequestIdentifier, string StageName, int StageAttempt, string JobName, int JobAttempt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Result,
    DateTimeOffset QueueTime,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? StartTime,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? FinishTime);
