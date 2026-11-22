namespace AdoPulse.Data;

/// <summary>Where a deployment came from (F-067).</summary>
public static class EnvironmentKinds
{
    /// <summary>A YAML pipeline deploying to an Azure DevOps environment (Environment Deployment Records).</summary>
    public const string Yaml = "yaml";

    /// <summary>A classic release pipeline deploying to a stage (Release Deployments).</summary>
    public const string Release = "release";
}

/// <summary>
/// A finished deployment (F-067): to a YAML environment (an EnvironmentDeploymentExecutionRecord) or to a classic release
/// stage (a release Deployment): which environment or stage and pipeline, the result, and its times. No person is kept.
/// </summary>
public sealed class EnvironmentDeployment
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Project { get; set; }

    /// <summary><see cref="EnvironmentKinds.Yaml"/> or <see cref="EnvironmentKinds.Release"/>.</summary>
    public string Kind { get; set; } = EnvironmentKinds.Yaml;

    /// <summary>The environment's id, or for a classic release the stage's (release definition environment) id.</summary>
    public int EnvironmentId { get; set; }

    /// <summary>The environment's name when the record was read.</summary>
    public required string Environment { get; set; }

    /// <summary>The record's (or release deployment's) id; unique per profile, collection, kind, and environment.</summary>
    public long RecordId { get; set; }

    public int? PipelineId { get; set; }

    /// <summary>The pipeline (definition) that deployed, at most 256 characters.</summary>
    public required string Pipeline { get; set; }

    public string? StageName { get; set; }

    /// <summary>
    /// For YAML, the TaskResult: succeeded, succeededWithIssues, failed, canceled, skipped, or abandoned. For a classic
    /// release, the DeploymentStatus: succeeded, partiallySucceeded, or failed.
    /// </summary>
    public required string Result { get; set; }

    public DateTimeOffset? QueueTime { get; set; }

    public DateTimeOffset? StartTime { get; set; }

    public DateTimeOffset FinishTime { get; set; }
}
