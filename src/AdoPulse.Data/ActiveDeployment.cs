namespace AdoPulse.Data;

/// <summary>States of an <see cref="ActiveDeployment"/> (F-088).</summary>
public static class ActiveDeploymentStates
{
    /// <summary>Started and not finished.</summary>
    public const string InProgress = "inProgress";

    /// <summary>Queued and not started: waiting for an agent, an approval, a gate, or a schedule.</summary>
    public const string Waiting = "waiting";
}

/// <summary>
/// A deployment not finished yet (F-088), from the active deployments job's last successful read of its project. The
/// project's rows are replaced together, so they always come from one read (<see cref="CapturedAt"/>). No person is kept.
/// </summary>
public sealed class ActiveDeployment
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Project { get; set; }

    /// <summary><see cref="EnvironmentKinds.Yaml"/> or <see cref="EnvironmentKinds.Release"/>.</summary>
    public string Kind { get; set; } = EnvironmentKinds.Yaml;

    /// <summary>The environment's id, or for a classic release the stage's (release definition environment) id.</summary>
    public int EnvironmentId { get; set; }

    /// <summary>The environment's or stage's name, at most 256 characters.</summary>
    public required string Environment { get; set; }

    /// <summary>The record's (or release deployment's) id.</summary>
    public long RecordId { get; set; }

    public int? PipelineId { get; set; }

    /// <summary>The pipeline (definition) deploying, at most 256 characters.</summary>
    public required string Pipeline { get; set; }

    /// <summary>The release's name, for a classic release; at most 256 characters.</summary>
    public string? ReleaseName { get; set; }

    /// <summary><see cref="ActiveDeploymentStates.InProgress"/> or <see cref="ActiveDeploymentStates.Waiting"/>.</summary>
    public required string State { get; set; }

    /// <summary>The DeploymentOperationStatus of a classic release deployment (such as queuedForAgent); at most 64 characters.</summary>
    public string? OperationStatus { get; set; }

    public DateTimeOffset? QueueTime { get; set; }

    public DateTimeOffset? StartTime { get; set; }

    /// <summary>When the project's read that found it finished.</summary>
    public DateTimeOffset CapturedAt { get; set; }
}

/// <summary>
/// The active deployments job's reads of a project (F-088): when it last tried, so projects least recently tried go
/// first, and when a read last succeeded, which is the capture time of the project's <see cref="ActiveDeployment"/> rows.
/// </summary>
public sealed class ActiveDeploymentScan
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Project { get; set; }

    public DateTimeOffset TriedAt { get; set; }

    public DateTimeOffset? ReadAt { get; set; }
}
