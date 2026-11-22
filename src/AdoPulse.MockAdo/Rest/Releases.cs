using System.Text.Json.Serialization;

namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Release Definitions - List and Deployments - List, api-version 7.0
// https://learn.microsoft.com/en-us/rest/api/azure/devops/release/definitions/list?view=azure-devops-server-rest-7.0
// https://learn.microsoft.com/en-us/rest/api/azure/devops/release/deployments/list?view=azure-devops-server-rest-7.0
// Properties without a value are left out: Environments without $expand=Environments, and times a deployment has not reached.

public sealed record ReleaseProjectReference(Guid Id, string Name);

public sealed record ReleaseDefinitionShallowReference(int Id, string Name, string Path, string Url, ReleaseProjectReference ProjectReference);

public sealed record ReleaseEnvironmentShallowReference(int Id, string Name, string Url);

public sealed record ReleaseReference(int Id, string Name, DateTimeOffset CreatedOn, IdentityRef CreatedBy, ReleaseDefinitionShallowReference ReleaseDefinition);

public sealed record ReleaseDefinitionEnvironment(int Id, string Name, int Rank);

public sealed record ReleaseDefinition(
    int Id, string Name, string Path, string Url, int Revision, DateTimeOffset CreatedOn, IdentityRef CreatedBy, DateTimeOffset ModifiedOn,
    IdentityRef ModifiedBy, ReleaseProjectReference ProjectReference,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ReleaseDefinitionEnvironment>? Environments);

public sealed record ReleaseDeployment(
    int Id, ReleaseReference Release, ReleaseDefinitionShallowReference ReleaseDefinition, ReleaseEnvironmentShallowReference ReleaseEnvironment,
    int DefinitionEnvironmentId, int Attempt, string Reason, string DeploymentStatus, string OperationStatus, IdentityRef RequestedBy,
    IdentityRef RequestedFor, DateTimeOffset QueuedOn,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? StartedOn,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? CompletedOn, DateTimeOffset LastModifiedOn,
    IdentityRef LastModifiedBy, ReleaseProjectReference ProjectReference);
