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

/// <summary>
/// Build (build/builds/list and get, api-version 7.0), the fields AdoPulse reads. Result, start time,
/// and finish time are empty until the build reaches them.
/// </summary>
public sealed class Build
{
    public int Id { get; init; }

    public string? BuildNumber { get; init; }

    /// <summary>BuildStatus: notStarted, inProgress, cancelling, postponed, completed.</summary>
    public string? Status { get; init; }

    /// <summary>BuildResult: succeeded, partiallySucceeded, failed, canceled; empty until completed.</summary>
    public string? Result { get; init; }

    public DateTimeOffset? QueueTime { get; init; }

    public DateTimeOffset? StartTime { get; init; }

    public DateTimeOffset? FinishTime { get; init; }

    public DefinitionReference? Definition { get; init; }

    public TeamProjectReference? Project { get; init; }

    /// <summary>Who the build was requested for (F-050).</summary>
    public IdentityRef? RequestedFor { get; init; }
}

/// <summary>
/// IdentityRef (api-version 7.0): who did something, as builds, pull requests, pushes, and work item identity fields
/// carry it (F-050). Only the id, display name, and account name are read.
/// </summary>
public sealed class IdentityRef
{
    public string? Id { get; init; }

    public string? DisplayName { get; init; }

    /// <summary>The account, for example DOMAIN\user (Learn marks it deprecated in favour of domain and principal name, but sends it).</summary>
    public string? UniqueName { get; init; }

    /// <summary>
    /// An identity from a work item field such as System.ChangedBy: an identity object in the Learn 7.0 samples. Any
    /// other value (a "Name &lt;email&gt;" string, as System.AssignedTo sometimes is, or null) is not read as one.
    /// </summary>
    public static IdentityRef? From(System.Text.Json.JsonElement value)
    {
        if (value.ValueKind != System.Text.Json.JsonValueKind.Object)
        {
            return null;
        }
        static string? Text(System.Text.Json.JsonElement element, string name) =>
            element.TryGetProperty(name, out var property) && property.ValueKind == System.Text.Json.JsonValueKind.String ? property.GetString() : null;
        return new IdentityRef { Id = Text(value, "id"), DisplayName = Text(value, "displayName"), UniqueName = Text(value, "uniqueName") };
    }
}

/// <summary>GitPush (git/pushes/list, api-version 7.0): who pushed, and when (F-050).</summary>
/// <summary>A build or YAML pipeline definition, as Definitions - List gives it (F-076): only what the inventory counts.</summary>
public sealed class BuildDefinitionReference
{
    public int Id { get; init; }

    public string? Name { get; init; }
}

/// <summary>A commit, as Commits - Get Commits gives it (F-076): its id and when it was committed.</summary>
public sealed class GitCommitRef
{
    public string? CommitId { get; init; }

    public GitUserDate? Committer { get; init; }

    public GitUserDate? Author { get; init; }
}

public sealed class GitUserDate
{
    public string? Name { get; init; }

    public DateTimeOffset? Date { get; init; }
}

public sealed class GitPush
{
    public int PushId { get; init; }

    public DateTimeOffset Date { get; init; }

    public IdentityRef? PushedBy { get; init; }
}

/// <summary>EnvironmentInstance (Environments - List, api-version 7.0, F-067), the fields AdoPulse reads.</summary>
public sealed class EnvironmentInstance
{
    public int Id { get; init; }

    public string? Name { get; init; }
}

/// <summary>
/// EnvironmentDeploymentExecutionRecord (Environment Deployment Records - List, api-version 7.0, F-067), the fields
/// AdoPulse reads. Result and the times may be missing on a deployment that has not finished.
/// </summary>
public sealed class EnvironmentDeploymentRecord
{
    public long Id { get; init; }

    public int EnvironmentId { get; init; }

    public OrchestrationOwner? Definition { get; init; }

    public OrchestrationOwner? Owner { get; init; }

    public string? StageName { get; init; }

    public string? Result { get; init; }

    public DateTimeOffset? QueueTime { get; init; }

    public DateTimeOffset? StartTime { get; init; }

    public DateTimeOffset? FinishTime { get; init; }
}

/// <summary>ReleaseDefinition (Release Definitions - List, api-version 7.0, F-067), the fields AdoPulse reads.</summary>
public sealed class ReleaseDefinition
{
    public int Id { get; init; }

    public string? Name { get; init; }

    /// <summary>The stages, sent with $expand=Environments.</summary>
    public IReadOnlyList<ReleaseDefinitionEnvironment>? Environments { get; init; }
}

/// <summary>ReleaseDefinitionEnvironment: a stage of a release pipeline.</summary>
public sealed class ReleaseDefinitionEnvironment
{
    public int Id { get; init; }

    public string? Name { get; init; }

    public int Rank { get; init; }
}

/// <summary>A reference with an id and a name (ReleaseDefinitionShallowReference, ReleaseEnvironmentShallowReference, ReleaseReference).</summary>
public sealed class ReleaseNamedReference
{
    public int Id { get; init; }

    public string? Name { get; init; }
}

/// <summary>
/// Deployment (Release Deployments - List, api-version 7.0, F-067), the fields AdoPulse reads. The stage is
/// <see cref="DefinitionEnvironmentId"/> (the release definition environment) named by <see cref="ReleaseEnvironment"/>.
/// </summary>
public sealed class ReleaseDeploymentRecord
{
    public int Id { get; init; }

    public int DefinitionEnvironmentId { get; init; }

    public int Attempt { get; init; }

    /// <summary>DeploymentStatus: succeeded, partiallySucceeded, failed, inProgress, notDeployed, and so on.</summary>
    public string? DeploymentStatus { get; init; }

    /// <summary>DeploymentOperationStatus: queued, pending, queuedForAgent, phaseInProgress, and so on (F-088).</summary>
    public string? OperationStatus { get; init; }

    public ReleaseNamedReference? ReleaseDefinition { get; init; }

    public ReleaseNamedReference? ReleaseEnvironment { get; init; }

    public ReleaseNamedReference? Release { get; init; }

    public DateTimeOffset? QueuedOn { get; init; }

    public DateTimeOffset? StartedOn { get; init; }

    public DateTimeOffset? CompletedOn { get; init; }
}

/// <summary>DefinitionReference (inside Build): the pipeline a build ran.</summary>
public sealed class DefinitionReference
{
    public int Id { get; init; }

    public string? Name { get; init; }
}

/// <summary>TeamProjectReference (inside Build and DefinitionReference).</summary>
public sealed class TeamProjectReference
{
    public Guid Id { get; init; }

    public string? Name { get; init; }
}

/// <summary>Timeline (build/timeline/get, api-version 7.0).</summary>
public sealed class Timeline
{
    public Guid Id { get; init; }

    public IReadOnlyList<TimelineRecord>? Records { get; init; }
}

/// <summary>
/// TimelineRecord: a Stage, Phase, Job, or Task of a build, linked to its parent through ParentId.
/// </summary>
public sealed class TimelineRecord
{
    public Guid Id { get; init; }

    public Guid? ParentId { get; init; }

    /// <summary>Stage, Phase, Job, or Task.</summary>
    public string? Type { get; init; }

    public string? Name { get; init; }

    public int? Order { get; init; }

    /// <summary>TimelineRecordState: pending, inProgress, completed.</summary>
    public string? State { get; init; }

    /// <summary>TaskResult: succeeded, succeededWithIssues, failed, canceled, skipped, abandoned; empty until completed.</summary>
    public string? Result { get; init; }

    public DateTimeOffset? StartTime { get; init; }

    public DateTimeOffset? FinishTime { get; init; }

    public int? ErrorCount { get; init; }

    public int? WarningCount { get; init; }

    /// <summary>The record's errors and warnings (F-033 reads the first error of a failed task).</summary>
    public IReadOnlyList<Issue>? Issues { get; init; }

    /// <summary>The task a Task record runs (F-085); absent on records that run none.</summary>
    public TaskReference? Task { get; init; }
}

/// <summary>TaskReference (build/timeline/get, api-version 7.0): the task definition a timeline record runs.</summary>
public sealed class TaskReference
{
    public Guid Id { get; init; }

    public string? Name { get; init; }

    /// <summary>The task definition's version, such as 2.247.1.</summary>
    public string? Version { get; init; }
}

/// <summary>Issue (build/timeline/get, api-version 7.0): only the type and message are read.</summary>
public sealed class Issue
{
    /// <summary>IssueType: error, warning.</summary>
    public string? Type { get; init; }

    public string? Message { get; init; }
}

/// <summary>WorkItemQueryResult (wit/wiql/query-by-wiql, api-version 7.0): only the ids are read.</summary>
public sealed class WiqlResult
{
    public IReadOnlyList<WorkItemReference>? WorkItems { get; init; }
}

/// <summary>WorkItemReference inside a WIQL result.</summary>
public sealed class WorkItemReference
{
    public int Id { get; init; }
}

/// <summary>WorkItem (wit/work-items/list, api-version 7.0): its id and the fields asked for, by reference name.</summary>
public sealed class WorkItem
{
    public int Id { get; init; }

    public IReadOnlyDictionary<string, System.Text.Json.JsonElement>? Fields { get; init; }

    /// <summary>With <c>$expand=relations</c> (F-041): links, including attachments (<c>rel</c> AttachedFile).</summary>
    public IReadOnlyList<WorkItemRelation>? Relations { get; init; }
}

/// <summary>
/// WorkItemRelation (wit/work-items/list, api-version 7.0): an attachment is <c>rel</c> AttachedFile, its
/// <c>url</c> the attachment's, and its attributes (per the Learn samples) include authorizedDate, resourceSize, and name.
/// </summary>
public sealed class WorkItemRelation
{
    public string? Rel { get; init; }

    public string? Url { get; init; }

    public IReadOnlyDictionary<string, System.Text.Json.JsonElement>? Attributes { get; init; }
}

/// <summary>WorkItemType (wit/work-item-types/list, api-version 7.0), the fields AdoPulse reads.</summary>
public sealed class WorkItemType
{
    public string? Name { get; init; }

    public string? ReferenceName { get; init; }

    public bool IsDisabled { get; init; }
}

/// <summary>
/// WorkItemStateColor (wit/work-item-type-states/list, api-version 7.0). Category is a plain string; AdoPulse
/// knows Proposed, InProgress, Resolved, Completed, and Removed but shows any value the server sends.
/// </summary>
public sealed class WorkItemStateColor
{
    public string? Name { get; init; }

    public string? Color { get; init; }

    public string? Category { get; init; }
}

/// <summary>
/// A page of an Analytics OData entity set (F-044): the rows, and the link to the next page when Analytics
/// pages a large result. Source: Microsoft Learn, OData query guidelines (server-driven paging), Server 2022.
/// https://learn.microsoft.com/en-us/azure/devops/report/extend-analytics/odata-query-guidelines?view=azure-devops-2022
/// </summary>
public sealed class ODataPage<T>
{
    [JsonPropertyName("value")]
    public IReadOnlyList<T>? Value { get; init; }

    [JsonPropertyName("@odata.nextLink")]
    public string? NextLink { get; init; }
}

/// <summary>
/// One row of WorkItems?$apply=groupby((WorkItemType, State), aggregate($count as Count)) (F-044).
/// Source: Microsoft Learn, Aggregate work tracking data using Analytics, Server 2022.
/// https://learn.microsoft.com/en-us/azure/devops/report/extend-analytics/aggregated-data-analytics?view=azure-devops-2022
/// </summary>
public sealed class WorkItemTypeStateCount
{
    [JsonPropertyName("WorkItemType")]
    public string? WorkItemType { get; init; }

    [JsonPropertyName("State")]
    public string? State { get; init; }

    [JsonPropertyName("Count")]
    public int Count { get; init; }
}

/// <summary>
/// TestRun (test/runs/query, api-version 7.0, F-042): only what AdoPulse reads. unanalyzedTests is, in Learn's
/// words, the "Number of failed tests in the run."
/// https://learn.microsoft.com/en-us/rest/api/azure/devops/test/runs/query?view=azure-devops-server-rest-7.0
/// </summary>
public sealed class TestRun
{
    public int Id { get; init; }

    public ShallowReference? Build { get; init; }

    public ShallowReference? Project { get; init; }

    public PipelineReference? PipelineReference { get; init; }

    public bool IsAutomated { get; init; }

    /// <summary>TestRunState: Unspecified, NotStarted, InProgress, Completed, Waiting, Aborted, NeedsInvestigation.</summary>
    public string? State { get; init; }

    public int TotalTests { get; init; }

    public int PassedTests { get; init; }

    public int UnanalyzedTests { get; init; }

    public int IncompleteTests { get; init; }

    public int NotApplicableTests { get; init; }

    public DateTimeOffset? StartedDate { get; init; }

    public DateTimeOffset? CompletedDate { get; init; }

    public DateTimeOffset? LastUpdatedDate { get; init; }
}

/// <summary>ShallowReference (test/runs, api-version 7.0): the id is a string.</summary>
public sealed class ShallowReference
{
    public string? Id { get; init; }

    public string? Name { get; init; }
}

/// <summary>PipelineReference (test/runs, api-version 7.0).</summary>
public sealed class PipelineReference
{
    public int PipelineId { get; init; }
}

/// <summary>
/// One row of the flaky tests query on Analytics TestResultsDaily (F-042): a pipeline and test with their summed
/// result counts. Grouped navigation properties come back as nested objects.
/// Source: Microsoft Learn, Test Analytics entity reference, Server 2022.
/// https://learn.microsoft.com/en-us/azure/devops/report/analytics/entity-reference-test-plans?view=azure-devops-2022
/// </summary>
public sealed class FlakyTestRow
{
    [JsonPropertyName("Pipeline")]
    public AnalyticsPipeline? Pipeline { get; init; }

    [JsonPropertyName("Test")]
    public AnalyticsTest? Test { get; init; }

    [JsonPropertyName("ResultCount")]
    public int ResultCount { get; init; }

    [JsonPropertyName("ResultPassCount")]
    public int ResultPassCount { get; init; }

    [JsonPropertyName("ResultFailCount")]
    public int ResultFailCount { get; init; }

    [JsonPropertyName("ResultFlakyCount")]
    public int ResultFlakyCount { get; init; }
}

public sealed class AnalyticsPipeline
{
    [JsonPropertyName("PipelineName")]
    public string? PipelineName { get; init; }
}

public sealed class AnalyticsTest
{
    [JsonPropertyName("TestName")]
    public string? TestName { get; init; }

    [JsonPropertyName("ContainerName")]
    public string? ContainerName { get; init; }
}

/// <summary>
/// GitPullRequest (git/pull-requests/get-pull-requests-by-project, api-version 7.0, F-043): only what AdoPulse
/// reads. Author and reviewer identities are deliberately not read.
/// https://learn.microsoft.com/en-us/rest/api/azure/devops/git/pull-requests/get-pull-requests-by-project?view=azure-devops-server-rest-7.0
/// </summary>
public sealed class GitPullRequest
{
    public int PullRequestId { get; init; }

    /// <summary>PullRequestStatus: notSet, active, abandoned, completed.</summary>
    public string? Status { get; init; }

    public string? Title { get; init; }

    public DateTimeOffset? CreationDate { get; init; }

    public DateTimeOffset? ClosedDate { get; init; }

    public bool IsDraft { get; init; }

    /// <summary>PullRequestAsyncStatus: notSet, queued, conflicts, succeeded, rejectedByPolicy, failure.</summary>
    public string? MergeStatus { get; init; }

    public string? TargetRefName { get; init; }

    public GitRepositoryReference? Repository { get; init; }

    public IReadOnlyList<ReviewerVote>? Reviewers { get; init; }

    /// <summary>Who opened the pull request (F-050).</summary>
    public IdentityRef? CreatedBy { get; init; }
}

/// <summary>GitRepository (git/repositories/list, api-version 7.0): only what AdoPulse reads.</summary>
public sealed class GitRepositoryReference
{
    public Guid Id { get; init; }

    public string? Name { get; init; }

    public bool IsDisabled { get; init; }
}

/// <summary>
/// The vote of an IdentityRefWithVote: 10 approved, 5 approved with suggestions, 0 no vote, -5 waiting for author,
/// -10 rejected. Only the vote and whether the reviewer is required are read, never who they are.
/// </summary>
public sealed class ReviewerVote
{
    public int Vote { get; init; }

    public bool IsRequired { get; init; }
}
