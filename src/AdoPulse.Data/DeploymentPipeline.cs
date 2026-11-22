namespace AdoPulse.Data;

/// <summary>A pipeline an Admin marked as a deployment (F-060): its runs count for the DORA metrics.</summary>
public sealed class DeploymentPipeline
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Project { get; set; }

    public int DefinitionId { get; set; }

    /// <summary>The pipeline's name when it was marked, for showing it if it has no recent runs.</summary>
    public required string DefinitionName { get; set; }
}

/// <summary>
/// The deployment pipeline set of one connection (F-060): its version changes on every save, so an Admin saving a
/// list loaded before someone else's change is refused instead of silently overwriting it.
/// </summary>
public sealed class DeploymentPipelineSet
{
    public Guid ProfileId { get; set; }

    public Guid Version { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public required string UpdatedBy { get; set; }
}
